using System.Text;
using System.Text.Json.Nodes;

namespace MinerBot.Shared.Tests.Contracts
{
    // Reads the contract files the website copies into its own tests. Each text in them is its UTF-8 bytes in hex, so a text
    // PHP's json_decode refuses, or an editor would change, can't break a file. MinerBot.Tests and MinerBot.Dashboard.Tests
    // link this file and the contract files, to hold the parts that describe the bot and the dashboard to their own code.
    internal static class ContractFile
    {
        // Strict, so bytes that aren't UTF-8 throw rather than become U+FFFD
        static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Contracts");

        // The _hex fields that hold bytes other than a text's
        public static IReadOnlySet<string> ByteFields { get; } = new HashSet<string>(StringComparer.Ordinal) { "bytes_hex", "hmac_hex" };

        public static JsonObject Load(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, name)))!.AsObject();

        public static string? Word(JsonNode? node) => (string?)node;

        // The bytes a field whose name ends in _hex holds, or null
        public static byte[]? Bytes(JsonNode? node) => Word(node) is { } hex ? Convert.FromHexString(hex) : null;

        // The text a _hex field holds. Throws for bytes that aren't UTF-8.
        public static string? Text(JsonNode? node) => Bytes(node) is { } bytes ? Utf8.GetString(bytes) : null;

        // A text as the files hold it
        public static string? Hex(string? text) => text == null ? null : Convert.ToHexStringLower(Utf8.GetBytes(text));

        public static IEnumerable<JsonObject> Objects(JsonNode? list) => list!.AsArray().Select(item => item!.AsObject());

        public static IReadOnlyList<string> Words(JsonNode? list) => list!.AsArray().Select(item => Word(item)!).ToList();

        public static JsonArray Array(IEnumerable<JsonNode?> items) => new(items.ToArray());

        public static JsonArray Array(IEnumerable<string?> words) => new(words.Select(word => (JsonNode?)word).ToArray());

        // Where what the file holds differs from what the code gives, one line each, field by field, so a failure names every
        // difference at once. A text in a _hex field is shown as text too.
        public static IEnumerable<string> Differences(string where, JsonNode? file, JsonNode? code)
        {
            if (file is JsonObject fileObject && code is JsonObject codeObject)
            {
                foreach (var name in fileObject.Select(field => field.Key).Union(codeObject.Select(field => field.Key)))
                {
                    if (!fileObject.ContainsKey(name))
                        yield return $"{where}.{name}: the file doesn't have it, and the code gives {Show(name, codeObject[name])}";
                    else if (!codeObject.ContainsKey(name))
                        yield return $"{where}.{name}: the file has {Show(name, fileObject[name])}, which the code doesn't give";
                    else
                    {
                        foreach (var difference in Differences($"{where}.{name}", fileObject[name], codeObject[name]))
                            yield return difference;
                    }
                }
            }
            else if (file is JsonArray fileArray && code is JsonArray codeArray)
            {
                if (fileArray.Count != codeArray.Count)
                    yield return $"{where}: the file has {fileArray.Count} items, and the code gives {codeArray.Count}";

                for (var i = 0; i < Math.Min(fileArray.Count, codeArray.Count); i++)
                {
                    foreach (var difference in Differences($"{where}[{i}]", fileArray[i], codeArray[i]))
                        yield return difference;
                }
            }
            else if (file?.ToJsonString() != code?.ToJsonString())
                yield return $"{where}: the file has {Show(where, file)}, and the code gives {Show(where, code)}";
        }

        // Fails with every difference, if there are any
        public static void Check(IEnumerable<string> differences)
        {
            var found = differences.ToList();

            if (found.Count > 0)
                Assert.Fail($"{found.Count} differences between a contract file and the code:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");
        }

        static string Show(string where, JsonNode? value)
        {
            var json = value?.ToJsonString() ?? "null";
            var field = where;

            // The field's own name, without the list's place, as in unsigned_reasons_hex[1]
            while (field.EndsWith(']'))
                field = field[..field.LastIndexOf('[')];

            field = field[(field.LastIndexOf('.') + 1)..];

            if (!field.EndsWith("_hex", StringComparison.Ordinal) || ByteFields.Contains(field) || value is not JsonValue text || !text.TryGetValue<string>(out var hex))
                return json;

            try
            {
                return $"{json} ({Utf8.GetString(Convert.FromHexString(hex))})";
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException)
            {
                return json + " (not UTF-8 in hex)";
            }
        }
    }
}
