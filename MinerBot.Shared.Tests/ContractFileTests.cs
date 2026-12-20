using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using MinerBot.Shared.Requests;
using MinerBot.Shared.Steam;
using MinerBot.Shared.Tests.Contracts;
using MinerBot.Shared.Text;

namespace MinerBot.Shared.Tests
{
    // The contract files the website copies into its own tests, held to MinerBot.Shared's code: the signing layout and its
    // vectors, the list of request kinds, the request rules and the text inspector. Each case's answer is the code's, so a
    // change the files don't follow fails here, and its pull request then says the website must copy the files again.
    // MinerBot.Tests and MinerBot.Dashboard.Tests hold the parts that describe the bot and the dashboard.
    public class ContractFileTests
    {
        const string Signing = "request-signing-v1.json";
        const string Kinds = "request-kinds-v1.json";
        const string Rules = "request-rules-v1.json";
        const string Inspector = "text-inspector-v1.json";

        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        static string? Word(JsonNode? node) => ContractFile.Word(node);

        static bool PhpOnly(JsonObject example) => example["php_only"] is { } phpOnly && (bool)phpOnly;

        // A row as bot_commands hands it back, read as the bot reads it: IDs in decimal, times in UTC, texts in UTF-8. In a
        // php_only row, bytes that aren't UTF-8 are read as lone surrogates, as a lenient reader keeps them.
        static RequestFields Fields(JsonNode? row, bool phpOnly = false) => new(
            Word(row!["request_key"])!,
            Word(row["kind"])!,
            Id(row["actor_id"]) ?? 0,
            TextOf(row["actor_name_hex"], phpOnly)!,
            Word(row["actor_role"])!,
            Id(row["guild_id"]),
            Id(row["channel_id"]),
            TextOf(row["argument_hex"], phpOnly),
            Time(row["created_at"]),
            Time(row["expires_at"]));

        static ulong? Id(JsonNode? node) => Word(node) is { } id ? ulong.Parse(id, NumberStyles.None, Invariant) : null;

        // Up to seven digits after the second, so a time past the millisecond reads as one
        static DateTime Time(JsonNode? node) =>
            DateTime.ParseExact(Word(node)!, "yyyy-MM-dd HH:mm:ss.FFFFFFF", Invariant, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        static string? TextOf(JsonNode? node, bool phpOnly) =>
            !phpOnly ? ContractFile.Text(node) : ContractFile.Bytes(node) is { } bytes ? Escaped(bytes) : null;

        // Bytes that aren't UTF-8 as lone surrogates, U+DC80 to U+DCFF, one for each byte, and the rest as the text it is
        static string Escaped(byte[] bytes)
        {
            var text = new StringBuilder();

            for (var i = 0; i < bytes.Length;)
            {
                if (Rune.DecodeFromUtf8(bytes.AsSpan(i), out var rune, out var used) == System.Buffers.OperationStatus.Done)
                {
                    text.Append(rune.ToString());
                    i += used;
                }
                else
                    text.Append((char)(0xDC00 + bytes[i++]));
            }

            return text.ToString();
        }

        static bool RefusedByUtf8(JsonNode? node)
        {
            try
            {
                ContractFile.Text(node);
                return false;
            }
            catch (DecoderFallbackException)
            {
                return true;
            }
        }

        // What bot_commands hands back for each value, which is what the bot verifies
        static string Stored(ulong id) => id.ToString(Invariant);

        static string Stored(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss.fff", Invariant);

        static JsonObject Row(RequestFields fields) => new()
        {
            ["request_key"] = fields.RequestKey,
            ["kind"] = fields.Kind,
            ["actor_id"] = Stored(fields.ActorId),
            ["actor_name_hex"] = ContractFile.Hex(fields.ActorName),
            ["actor_role"] = fields.ActorRole,
            ["guild_id"] = fields.GuildId is { } guild ? Stored(guild) : null,
            ["channel_id"] = fields.ChannelId is { } channel ? Stored(channel) : null,
            ["argument_hex"] = ContractFile.Hex(fields.Argument),
            ["created_at"] = Stored(fields.CreatedAt),
            ["expires_at"] = Stored(fields.ExpiresAt)
        };

        // A base row with a case's changes
        static JsonObject Changed(JsonNode? row, JsonNode? change)
        {
            var changed = row!.DeepClone().AsObject();

            foreach (var (field, value) in change!.AsObject())
            {
                Assert.Contains(field, changed);
                changed[field] = value?.DeepClone();
            }

            return changed;
        }

        // A case without its name, its note and the fields it gives the code, which leaves what the code must give
        static JsonObject Given(JsonObject example, params string[] without)
        {
            var given = example.DeepClone().AsObject();

            foreach (var field in without.Append("name").Append("note"))
                given.Remove(field);

            return given;
        }

        static bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        static IEnumerable<object?[]> Examples(Type tests, string method) =>
            tests.GetMethod(method)!.GetCustomAttributes<InlineDataAttribute>().Select(example => example.Data);

        // Every vector's row is in the form bot_commands hands back, and signs to the bytes and the HMAC the file gives, as
        // the website's signer must
        [Fact]
        public void SigningVectorsSignAsTheFileSays()
        {
            var file = ContractFile.Load(Signing);
            var key = RequestSigning.ParseKey(Word(file["key"]));
            var differences = new List<string>();

            Assert.NotNull(key);
            Assert.Equal("minerbot-request-v1"u8.ToArray(), ContractFile.Bytes(file["prefix_hex"]));
            Assert.Equal(["request_key", "kind", "actor_id", "actor_name", "actor_role", "guild_id", "channel_id", "argument", "created_at", "expires_at"],
                ContractFile.Words(file["field_order"]));

            foreach (var vector in ContractFile.Objects(file["vectors"]))
            {
                var name = Word(vector["name"])!;
                var fields = Fields(vector["row"]);
                var bytes = RequestSigning.CanonicalBytes(fields);

                differences.AddRange(ContractFile.Differences(name, Given(vector), new JsonObject
                {
                    ["row"] = Row(fields),
                    ["length"] = bytes.Length,
                    ["bytes_hex"] = Convert.ToHexStringLower(bytes),
                    ["hmac_hex"] = Convert.ToHexStringLower(RequestSigning.Sign(key, fields)),
                    ["rules_problem_hex"] = ContractFile.Hex(RequestRules.Problem(fields))
                }));

                if (!RequestSigning.Verify(key, fields, ContractFile.Bytes(vector["hmac_hex"])))
                    differences.Add($"{name}: the file's HMAC doesn't verify");
            }

            ContractFile.Check(differences);
        }

        // The file holds RequestSigningTests' four vectors as that test has them, with the same key, and the two it adds do
        // what they're there for: a server ID past PHP's largest integer, and a status text at its limit in UTF-16 units,
        // which count each of its four-byte emoji twice and its combining marks apart
        [Fact]
        public void TheFileHoldsTheTestsVectors()
        {
            var file = ContractFile.Load(Signing);
            var vectors = ContractFile.Objects(file["vectors"]).ToDictionary(vector => Word(vector["name"])!);
            var tests = (IDictionary)typeof(RequestSigningTests).GetField("Vectors", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

            Assert.Equal(["V1", "V2", "V3", "V4", "V5", "V6"], vectors.Keys);
            Assert.Equal(4, tests.Count);
            Assert.Equal(Convert.ToHexStringLower(Enumerable.Range(0, 32).Select(value => (byte)value).ToArray()), Word(file["key"]));

            foreach (DictionaryEntry entry in tests)
            {
                var test = (ITuple)entry.Value!;
                var vector = vectors[(string)entry.Key];

                Assert.Equal((RequestFields)test[0]!, Fields(vector["row"]));
                Assert.Equal(Convert.ToHexStringLower(Convert.FromHexString(string.Concat((string[])test[1]!).Replace(" ", ""))), Word(vector["bytes_hex"]));
                Assert.Equal((int)test[2]!, (int)vector["length"]!);
                Assert.Equal((string)test[3]!, Word(vector["hmac_hex"]));
            }

            var refresh = Fields(vectors["V5"]["row"]);

            Assert.Equal(RequestKinds.GuildRefresh, refresh.Kind);
            Assert.Equal(20, Stored(refresh.GuildId!.Value).Length);
            Assert.True(refresh.GuildId > (ulong)long.MaxValue);

            var status = Fields(vectors["V6"]["row"]);

            Assert.Equal(RequestKinds.StatusSet, status.Kind);
            Assert.Equal(RequestRules.StatusTextLimit, status.Argument!.Length);
            Assert.Null(RequestRules.StatusTextProblem(status.Argument));
            Assert.Contains(status.Argument.EnumerateRunes(), rune => rune.Utf8SequenceLength == 4);
            Assert.Contains(status.Argument.EnumerateRunes(), rune => Rune.GetUnicodeCategory(rune) == UnicodeCategory.NonSpacingMark);
        }

        // A signer uses a key setting only in its one form, and says what's wrong with any other in words that never quote
        // it. And it refuses each row the file refuses: a field the table needs is missing, or a time, an ID or a text isn't
        // in the form the bot reads back, so what it signed would never verify.
        [Fact]
        public void SigningRefusalsAreRefused()
        {
            var file = ContractFile.Load(Signing);
            var vectors = ContractFile.Objects(file["vectors"]).ToDictionary(vector => Word(vector["name"])!);
            var differences = new List<string>();

            foreach (var setting in ContractFile.Objects(file["keys"]))
            {
                var name = Word(setting["name"])!;
                var key = Word(setting["key"]);
                var problem = RequestSigning.KeyProblem(key);

                differences.AddRange(ContractFile.Differences(name, Given(setting, "key"), new JsonObject { ["problem_hex"] = ContractFile.Hex(problem) }));

                if ((problem == null) != (RequestSigning.ParseKey(key) is { Length: RequestSigning.KeyLength }))
                    differences.Add($"{name}: the key parses as its problem doesn't say");
            }

            foreach (var refusal in ContractFile.Objects(file["refusals"]))
            {
                var name = Word(refusal["name"])!;
                var because = Word(refusal["because"]);
                var change = refusal["change"]!.AsObject();
                var row = Changed(vectors[Word(refusal["base"])!]["row"], change);

                if (change.Count == 0)
                    differences.Add($"{name}: it changes nothing");

                if (PhpOnly(refusal) != (because == "utf8"))
                    differences.Add($"{name}: only a text that isn't UTF-8 is php_only");

                var refused = because switch
                {
                    "missing" => change.All(field => field.Value is null && field.Key is "request_key" or "kind" or "actor_name_hex" or "actor_role")
                        && Throws(() => RequestSigning.CanonicalBytes(Fields(row))),
                    "time" => change.All(field => field.Key is "created_at" or "expires_at" && Stored(Time(field.Value)) != Word(field.Value))
                        && Throws(() => RequestSigning.CanonicalBytes(Fields(row))),
                    "id" => change.All(field => field.Key is "actor_id" or "guild_id" or "channel_id"
                        && !(ulong.TryParse(Word(field.Value), NumberStyles.None, Invariant, out var id) && Stored(id) == Word(field.Value))),
                    "utf8" => change.All(field => field.Key.EndsWith("_hex", StringComparison.Ordinal) && RefusedByUtf8(field.Value))
                        && Throws(() => RequestSigning.CanonicalBytes(Fields(row, phpOnly: true))),
                    _ => false
                };

                if (!refused)
                    differences.Add($"{name}: the code doesn't refuse it because {because}");
            }

            ContractFile.Check(differences);

            // The refusals the website's signer is written against
            Assert.Contains(ContractFile.Objects(file["keys"]), setting => Word(setting["name"]) == "a key in capitals" && setting["problem_hex"] is not null);
            Assert.Contains(ContractFile.Objects(file["refusals"]), refusal => Word(refusal["name"]) == "a null kind");
            Assert.Contains(ContractFile.Objects(file["refusals"]), refusal => Word(refusal["name"]) == "four fraction digits");
            Assert.Contains(ContractFile.Objects(file["refusals"]), refusal => Word(refusal["because"]) == "utf8");
        }

        static string ArgumentWord(RequestArgument argument) => argument switch
        {
            RequestArgument.None => "none",
            RequestArgument.Reason => "reason",
            RequestArgument.StatusText => "status_text",
            RequestArgument.CustomLinkName => "custom_link_name",
            _ => argument.ToString()
        };

        static int Seconds(TimeSpan span) => (int)span.TotalSeconds;

        // The list of kinds is RequestKinds' list, which both apps use, field by field and in its order, with the words of
        // the roles, the states and the direct messages' states
        [Fact]
        public void KindsFileIsTheSharedList()
        {
            var file = ContractFile.Load(Kinds);
            var kinds = ContractFile.Array(RequestKinds.All.Select(kind => (JsonNode)new JsonObject
            {
                ["word"] = kind.Word,
                ["label_hex"] = ContractFile.Hex(kind.Label),
                ["roles"] = ContractFile.Array(kind.Roles),
                ["limit"] = kind.Limit,
                ["window_seconds"] = Seconds(kind.Window),
                ["counted_with"] = ContractFile.Array(kind.CountedWith),
                ["per_server"] = kind.PerServer,
                ["expiry_seconds"] = Seconds(kind.Expiry),
                ["action_limit_seconds"] = Seconds(kind.ActionLimit),
                ["needs_server"] = kind.NeedsServer,
                ["needs_channel"] = kind.NeedsChannel,
                ["argument"] = ArgumentWord(kind.Argument),
                ["job"] = kind.Job,
                ["owner_only"] = kind.OwnerOnly,
                ["who_may_ask_hex"] = ContractFile.Hex(kind.WhoMayAsk)
            }));

            ContractFile.Check(
            [
                .. ContractFile.Differences("roles", file["roles"], ContractFile.Array(RequestRoles.All)),
                .. ContractFile.Differences("states", file["states"], ContractFile.Array(RequestStates.All)),
                .. ContractFile.Differences("dm_states", file["dm_states"], ContractFile.Array(RequestDmStates.All)),
                .. ContractFile.Differences("kinds", file["kinds"], kinds)
            ]);

            // The dashboard's part, which its own tests hold, names the same kinds in the same order
            Assert.Equal(RequestKinds.All.Select(kind => kind.Word), ContractFile.Objects(file["dashboard"]!["kinds"]).Select(kind => Word(kind["word"])));
        }

        // Each case gives the problem the file says, in the rule's own words, or none. The rule's words never quote the
        // text, and a kind's details check gives its text the same words. Bytes that aren't UTF-8 are refused by strict
        // decoding, and the words they're given are what the rules say of a broken character.
        [Fact]
        public void EveryRuleCaseGivesItsProblem()
        {
            var file = ContractFile.Load(Rules);
            var bases = file["bases"]!.AsObject();
            var differences = new List<string>();

            differences.AddRange(ContractFile.Differences("limits", file["limits"], new JsonObject
            {
                ["kind_characters"] = RequestRules.KindLimit,
                ["role_characters"] = RequestRules.RoleLimit,
                ["name_code_points"] = RequestRules.NameLimit,
                ["argument_code_points"] = RequestRules.ArgumentLimit,
                ["reason_code_points"] = RequestRules.ReasonLimit,
                ["status_text_utf16_units"] = RequestRules.StatusTextLimit,
                ["custom_link_name_characters"] = SteamIds.CustomLinkNameLimit
            }));

            Assert.Equal(RequestKinds.All.Select(kind => kind.Word).Order(StringComparer.Ordinal), bases.Select(row => row.Key));

            foreach (var (word, row) in bases)
            {
                if (Fields(row).Kind != word || RequestRules.Problem(Fields(row)) is not null)
                    differences.Add($"bases.{word}: it isn't a row of its kind that passes");
            }

            (string List, Func<string?, string?> Rule, string Kind)[] texts =
            [
                ("status_text", RequestRules.StatusTextProblem, RequestKinds.StatusSet),
                ("reason", RequestRules.ReasonProblem, RequestKinds.PostsPause),
                ("custom_link_name", RequestRules.CustomLinkNameProblem, RequestKinds.SteamLookup)
            ];

            foreach (var (list, rule, kind) in texts)
            {
                var good = Fields(bases[kind]);

                foreach (var example in ContractFile.Objects(file[list]))
                {
                    var name = $"{list}: {Word(example["name"])}";
                    var phpOnly = PhpOnly(example);
                    var text = TextOf(example["text_hex"], phpOnly);
                    var problem = rule(text);

                    differences.AddRange(ContractFile.Differences(name, Given(example, "text_hex", "php_only"), new JsonObject { ["problem_hex"] = ContractFile.Hex(problem) }));

                    if (phpOnly && !RefusedByUtf8(example["text_hex"]))
                        differences.Add($"{name}: it's php_only, but its text is UTF-8");

                    if (RequestRules.DetailsProblem(good with { Argument = text }) != problem)
                        differences.Add($"{name}: the details check of {kind} gives other words");

                    if (problem != null && text is { Length: > 3 } && problem.Contains(text, StringComparison.Ordinal))
                        differences.Add($"{name}: the words quote the text");
                }
            }

            foreach (var example in ContractFile.Objects(file["rows"]))
            {
                var name = $"rows: {Word(example["name"])}";
                var phpOnly = PhpOnly(example);
                var fields = Fields(Changed(bases[Word(example["base"])!], example["change"]), phpOnly);

                differences.AddRange(ContractFile.Differences(name, Given(example, "base", "change", "php_only"), new JsonObject
                {
                    ["form_problem_hex"] = ContractFile.Hex(RequestRules.FormProblem(fields)),
                    ["problem_hex"] = ContractFile.Hex(RequestRules.Problem(fields)),
                    ["details_problem_hex"] = ContractFile.Hex(RequestRules.DetailsProblem(fields))
                }));

                if (phpOnly && !example["change"]!.AsObject().Any(field => field.Key.EndsWith("_hex", StringComparison.Ordinal) && RefusedByUtf8(field.Value)))
                    differences.Add($"{name}: it's php_only, but its texts are UTF-8");
            }

            ContractFile.Check(differences);
        }

        // Every example of RequestRulesTests is in the file by its name, allowed or refused as the test has it, unless the
        // file says why it stays on the C# side
        [Fact]
        public void EveryRuleExampleOfTheTestsIsInTheFile()
        {
            var file = ContractFile.Load(Rules);
            var csharpOnly = ContractFile.Objects(file["csharp_only"]).Select(example => (Word(example["list"]), Word(example["name"]))).ToList();
            var examples = new List<(string?, string?)>();
            var missing = new List<string>();

            foreach (var (method, list) in new[] { ("StatusTextRules", "status_text"), ("PauseReasonRules", "reason"), ("CustomLinkNameRules", "custom_link_name") })
            {
                var cases = ContractFile.Objects(file[list]).ToDictionary(example => Word(example["name"])!);

                foreach (var example in Examples(typeof(RequestRulesTests), method))
                {
                    var (name, allowed) = ((string)example[0]!, (bool)example[1]!);

                    examples.Add((list, name));

                    if (csharpOnly.Contains((list, name)))
                    {
                        if (cases.ContainsKey(name))
                            missing.Add($"{list}: {name} is in the file, and kept on the C# side");
                    }
                    else if (!(cases.TryGetValue(name, out var found) && (found["problem_hex"] is null) == allowed))
                        missing.Add($"{list}: {name}, {(allowed ? "allowed" : "refused")}, isn't in the file");
                }
            }

            var rows = ContractFile.Objects(file["rows"]).ToDictionary(example => Word(example["name"])!);

            foreach (var example in Examples(typeof(RequestRulesTests), nameof(RequestRulesTests.RowsNotInTheDashboardsFormAreRefused)))
            {
                var name = (string)example[0]!;

                examples.Add(("rows", name));

                if (csharpOnly.Contains(("rows", name)))
                {
                    if (rows.ContainsKey(name))
                        missing.Add($"rows: {name} is in the file, and kept on the C# side");
                }
                else if (!(rows.TryGetValue(name, out var found) && found["form_problem_hex"] is not null))
                    missing.Add($"rows: {name}, refused, isn't in the file");
            }

            // Each example is in the file once, or kept on the C# side, and nothing is kept that isn't an example
            Assert.Empty(missing);
            Assert.All(csharpOnly, example => Assert.Contains(example, examples));
        }

        // What a row changes, without the values: each field to null, to 0 or to another value
        static string Shape(JsonObject change) => string.Join(", ", change
            .Select(field => field.Key + ": " + (Word(field.Value) switch { null => "null", "0" => "0", _ => "a value" }))
            .Order(StringComparer.Ordinal));

        // The rows also hold RequestRulesTests' form cases, kind by kind as DetailsFitEachKindsTable makes them: each kind as
        // its table says, with a server, a channel or a text it doesn't take, without one it needs, and with server or channel
        // 0. So a port of the details check meets every kind's rules, and a kind the list gains fails here until the file has
        // its rows. Their words are held to the code above.
        [Fact]
        public void RowsCoverEveryKindsTable()
        {
            var rows = ContractFile.Objects(ContractFile.Load(Rules)["rows"]).Select(row => (Word(row["base"]), Shape(row["change"]!.AsObject()))).ToHashSet();
            var missing = new List<string>();

            foreach (var kind in RequestKinds.All)
            {
                List<string> changes =
                [
                    "",
                    kind.NeedsServer ? "guild_id: null" : "guild_id: a value",
                    kind.NeedsChannel ? "channel_id: null" : "channel_id: a value",
                    kind.Argument == RequestArgument.None ? "argument_hex: a value" : "argument_hex: null"
                ];

                if (kind.NeedsServer)
                    changes.Add("guild_id: 0");

                if (kind.NeedsChannel)
                    changes.Add("channel_id: 0");

                missing.AddRange(changes.Where(change => !rows.Contains((kind.Word, change)))
                    .Select(change => $"{kind.Word}: no row that changes {(change.Length == 0 ? "nothing" : change)}"));
            }

            Assert.Empty(missing);
        }

        static int ByteAt(string text, int index) => Utf8.GetByteCount(text.AsSpan(0, index));

        static JsonArray Matches(string? text, IEnumerable<TextMatch> matches) => ContractFile.Array(matches.Select(match => (JsonNode)new JsonObject
        {
            ["at_utf16"] = match.Index,
            ["at_byte"] = ByteAt(text!, match.Index),
            ["text_hex"] = ContractFile.Hex(match.Text)
        }));

        // Each text's hidden characters, mentions and links are what Inspect finds, where it finds them, and its text with
        // the hidden characters shown as codes is what Reveal makes
        [Fact]
        public void EveryInspectorCaseFindsWhatTheFileSays()
        {
            var differences = new List<string>();

            foreach (var example in ContractFile.Objects(ContractFile.Load(Inspector)["cases"]))
            {
                var text = ContractFile.Text(example["text_hex"]);
                var findings = TextInspector.Inspect(text);

                differences.AddRange(ContractFile.Differences(Word(example["name"])!, Given(example, "text_hex"), new JsonObject
                {
                    ["hidden"] = ContractFile.Array(findings.Hidden.Select(hidden => (JsonNode)new JsonObject
                    {
                        ["at_utf16"] = hidden.Index,
                        ["at_byte"] = ByteAt(text!, hidden.Index),
                        ["code"] = hidden.Code,
                        ["name_hex"] = ContractFile.Hex(hidden.Name),
                        ["changes_direction"] = hidden.ChangesDirection
                    })),
                    ["mentions"] = Matches(text, findings.Mentions),
                    ["links"] = Matches(text, findings.Links),
                    ["reveal_hex"] = ContractFile.Hex(TextInspector.Reveal(text))
                }));
            }

            ContractFile.Check(differences);
        }

        // Every text TextInspectorTests' theories inspect, made as each theory makes it, is a case in the file. UTF-8 can't
        // hold the lone surrogate of BrokenSurrogateIsHidden, which isn't a theory.
        [Fact]
        public void EveryInspectorExampleOfTheTestsIsInTheFile()
        {
            var texts = ContractFile.Objects(ContractFile.Load(Inspector)["cases"]).Select(example => Word(example["text_hex"])).ToHashSet();
            var made = new Dictionary<string, Func<object?[], string?>>
            {
                [nameof(TextInspectorTests.DirectionControlsAreMarked)] = data => "abc" + char.ConvertFromUtf32((int)data[0]!) + "def",
                [nameof(TextInspectorTests.InvisibleCharactersAreFound)] = data => "x" + char.ConvertFromUtf32((int)data[0]!) + "y",
                [nameof(TextInspectorTests.StyleSelectorAfterWhatItStylesIsNotHidden)] = data => (string?)data[0],
                [nameof(TextInspectorTests.JoinerInsideAnEmojiIsNotHidden)] = data => (string?)data[0],
                [nameof(TextInspectorTests.JoinerOutsideAnEmojiIsHidden)] = data => (string?)data[0],
                [nameof(TextInspectorTests.StyleSelectorWithNothingToStyleIsHidden)] = data => (string?)data[0],
                [nameof(TextInspectorTests.VisibleTextHasNothingHidden)] = data => (string?)data[0],
                [nameof(TextInspectorTests.EachMentionIsFound)] = data => $"Hello {data[0]} there",
                [nameof(TextInspectorTests.MentionLookalikesAreNot)] = data => (string?)data[0],
                [nameof(TextInspectorTests.EachLinkIsFound)] = data => $"See {data[0]} now",
                [nameof(TextInspectorTests.LinkLookalikesAreNot)] = data => (string?)data[0]
            };

            var theories = typeof(TextInspectorTests).GetMethods().Where(method => method.GetCustomAttributes<InlineDataAttribute>().Any()).Select(method => method.Name);

            Assert.Equal(theories.Order(StringComparer.Ordinal), made.Keys.Order(StringComparer.Ordinal));

            Assert.Empty(made.SelectMany(theory => Examples(typeof(TextInspectorTests), theory.Key)
                .Select(example => ContractFile.Hex(theory.Value(example)))
                .Where(text => !texts.Contains(text))
                .Select(text => $"{theory.Key}: {text}")));
        }

        // The maps whose keys are words of the data rather than fields
        static readonly HashSet<string> Maps = ["bases"];

        static readonly HashSet<string> Header = ["contract", "version", "about", "fields"];

        static bool IsHex(string text) => text.Length % 2 == 0 && text.All(char.IsAsciiHexDigitLower);

        // Every text a file holds, its fields' names included
        static IEnumerable<string> Strings(JsonNode? node) => node switch
        {
            JsonObject fields => fields.SelectMany(field => Strings(field.Value).Prepend(field.Key)),
            JsonArray items => items.SelectMany(Strings),
            JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String => [value.GetValue<string>()],
            _ => []
        };

        // Each field of the data, where it is, and whether a php_only case holds it
        static IEnumerable<(string Where, string Field, JsonNode? Value, bool PhpOnly)> Walk(string where, JsonNode? node, bool keyed = false, bool phpOnly = false)
        {
            if (node is JsonObject fields)
            {
                phpOnly |= fields["php_only"] is JsonValue flag && flag.TryGetValue<bool>(out var only) && only;

                foreach (var (field, value) in fields)
                {
                    if (!keyed)
                        yield return ($"{where}.{field}", field, value, phpOnly);

                    foreach (var inner in Walk($"{where}.{field}", value, !keyed && Maps.Contains(field), phpOnly))
                        yield return inner;
                }
            }
            else if (node is JsonArray items)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    foreach (var inner in Walk($"{where}[{i}]", items[i], false, phpOnly))
                        yield return inner;
                }
            }
        }

        // Every contract file is plain ASCII with LF line ends, names itself and its version, and says what each field it
        // uses means. Every _hex field is hexadecimal in small letters, and its text UTF-8 outside a php_only case, which
        // holds a text that isn't. Every list of cases is sorted by name, with no name twice. So the files read the same in
        // C# and PHP, and stay stable.
        [Fact]
        public void EveryFileDescribesItselfInAscii()
        {
            var files = Directory.GetFiles(ContractFile.Folder, "*.json").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToList();
            var differences = new List<string>();

            Assert.Equal(["bot-words-v1.json", Kinds, Rules, Signing, Inspector], files);

            foreach (var name in files)
            {
                var bytes = File.ReadAllBytes(Path.Combine(ContractFile.Folder, name));
                var other = System.Array.FindIndex(bytes, value => value is not ((byte)'\n' or (>= 0x20 and < 0x7F)));

                if (other >= 0)
                    differences.Add($"{name}: byte {other} isn't printable ASCII or LF");

                var file = ContractFile.Load(name);

                // A \u escape is ASCII bytes, whatever it stands for, and an escaped lone surrogate anywhere, a note included,
                // makes PHP's json_decode refuse the whole file. So every text the file holds must be ASCII once read.
                try
                {
                    differences.AddRange(Strings(file).Where(text => text.Any(letter => letter >= 0x80)).Select(text => $"{name}: \"{text}\" isn't ASCII once read"));
                }
                catch (InvalidOperationException exception)
                {
                    differences.Add($"{name}: a text can't be read: {exception.Message}");
                }

                var data = file.Where(field => !Header.Contains(field.Key)).ToList();
                var walked = data.SelectMany(field => Walk("", new JsonObject { [field.Key] = field.Value?.DeepClone() })).ToList();
                var used = walked.Select(field => field.Field).Concat(Header).Distinct().Order(StringComparer.Ordinal);
                var described = file["fields"]!.AsObject();

                if (name != Word(file["contract"]) + "-v1.json" || (int)file["version"]! != 1 || string.IsNullOrWhiteSpace(Word(file["about"])))
                    differences.Add($"{name}: it doesn't name itself, its version and what it holds");

                if (!used.SequenceEqual(described.Select(field => field.Key).Order(StringComparer.Ordinal)))
                    differences.Add($"{name}: it describes {string.Join(", ", described.Select(field => field.Key))}, and uses {string.Join(", ", used)}");

                differences.AddRange(described.Where(field => string.IsNullOrWhiteSpace(Word(field.Value))).Select(field => $"{name}: {field.Key} isn't described"));

                foreach (var (where, field, value, phpOnly) in walked.Where(field => field.Field.EndsWith("_hex", StringComparison.Ordinal)))
                {
                    IEnumerable<JsonNode?> hexes = value is JsonArray list ? list : new[] { value };

                    foreach (var hex in hexes.Where(hex => hex is not null))
                    {
                        if (!IsHex(Word(hex)!))
                            differences.Add($"{name}{where}: it isn't hexadecimal in small letters");
                        else if (!ContractFile.ByteFields.Contains(field) && !phpOnly && RefusedByUtf8(hex))
                            differences.Add($"{name}{where}: only a php_only case holds bytes that aren't UTF-8");
                    }
                }

                foreach (var (where, _, value, _) in walked.Where(field => field.Field == "php_only"))
                {
                    var holder = where[..^".php_only".Length] + ".";

                    if (value is not JsonValue flag || !flag.TryGetValue<bool>(out var only) || !only)
                        differences.Add($"{name}{where}: php_only is there only as true");
                    else if (!walked.Exists(field => field.Where.StartsWith(holder, StringComparison.Ordinal) && field.Field.EndsWith("_hex", StringComparison.Ordinal)
                        && !ContractFile.ByteFields.Contains(field.Field) && field.Value is JsonValue && IsHex(Word(field.Value)!) && RefusedByUtf8(field.Value)))
                        differences.Add($"{name}{holder}: it's php_only, but its texts are all UTF-8");
                }

                foreach (var (where, _, value, _) in walked.Where(field => field.Value is JsonArray { Count: > 0 } list && list.All(item => item is JsonObject named && named.ContainsKey("name"))))
                {
                    var names = value!.AsArray().Select(item => Word(item!["list"]) + "\n" + Word(item!["name"])).ToList();

                    if (!names.SequenceEqual(names.Order(StringComparer.Ordinal)) || names.Distinct().Count() != names.Count)
                        differences.Add($"{name}{where}: it isn't sorted by name, with no name twice");
                }
            }

            ContractFile.Check(differences);
        }
    }
}
