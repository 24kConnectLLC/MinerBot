using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DataAccessLibrary.Audit;
using DataAccessLibrary.Requests.Models;
using DataAccessLibrary.Status;
using MinerBot.Dashboard.Audit;
using MinerBot.Dashboard.Auth;
using MinerBot.Dashboard.Pages.Admin;
using MinerBot.Dashboard.Requests;
using MinerBot.Dashboard.Status;
using MinerBot.Shared.Requests;
using MinerBot.Shared.Tests.Contracts;

namespace MinerBot.Dashboard.Tests
{
    // The dashboard's own parts of the contract files the website copies: what it adds to each kind of request, the numbers
    // its pages state, and its labels for the bot's words. Only those: what describes the bot is held to the bot's own code
    // in MinerBot.Shared.Tests and MinerBot.Tests, never to the dashboard's copies. These go with the dashboard, once the
    // website keeps its copies as its own.
    public class DashboardContractTests
    {
        // Whether a person's requests of the kind count toward their hourly total: as many of them as the total, then one of
        // a kind with no share of its own
        static bool Counted(RequestKind kind)
        {
            var now = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
            var asked = Enumerable.Range(0, PersonLimits.Total).Select(_ => new AskedRow { kind = kind.Word, created_at = now.AddMinutes(-1) }).ToList();

            return PersonLimits.Check(RequestKinds.Find(RequestKinds.BotRestart)!, asked, now).Reached;
        }

        // The kinds whose control takes its own text as what's typed: those of the handlers that send a status text's
        // confirmation, read from the controls page's code
        static HashSet<string> TextTyped()
        {
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "dashboard-source", "Pages", "Admin", "Controls.cshtml.cs"));
            var handlers = Regex.Matches(source, @"SendAsync\(ControlWords\.(?<handler>\w+)[^;]*new Confirmation\.StatusText\(\)")
                .Select(match => (string)typeof(ControlWords).GetField(match.Groups["handler"].Value)!.GetValue(null)!)
                .ToList();

            if (handlers.Count == 0)
                Assert.Fail("No control on the controls page sends a status text's confirmation, so what status.set's control takes typed can't be read");

            return handlers.Select(handler => ControlsModel.Handlers[handler]).ToHashSet(StringComparer.Ordinal);
        }

        static string? Typed(RequestKind kind, HashSet<string> text) =>
            Confirmations.WordFor(kind) != null ? "word" : Confirmations.NeedsServer(kind) ? "server" : text.Contains(kind.Word) ? "text" : null;

        static int Seconds(TimeSpan span) => (int)span.TotalSeconds;

        // For each kind, the person's share and whether it counts toward their total, the fresh sign-in, and what's typed;
        // then the person's limits and the waits the request's page states
        [Fact]
        public void KindExtrasAreTheDashboardsOwn()
        {
            var text = TextTyped();

            ContractFile.Check(ContractFile.Differences("dashboard", ContractFile.Load("request-kinds-v1.json")["dashboard"], new JsonObject
            {
                ["kinds"] = ContractFile.Array(RequestKinds.All.Select(kind => (JsonNode)new JsonObject
                {
                    ["word"] = kind.Word,
                    ["person_share"] = PersonLimits.Share(kind),
                    ["person_counted"] = Counted(kind),
                    ["fresh_without_text"] = FreshSignIn.Needs(kind, null),
                    ["fresh_with_text"] = FreshSignIn.Needs(kind, "Back soon"),
                    ["typed"] = Typed(kind, text),
                    ["typed_word"] = Confirmations.WordFor(kind)
                })),
                ["person_total"] = PersonLimits.Total,
                ["person_window_seconds"] = Seconds(PersonLimits.Window),
                ["queued_grace_seconds"] = Seconds(RequestViews.Waits.QueuedGrace),
                ["running_grace_seconds"] = Seconds(RequestViews.Waits.RunningGrace),
                ["dm_wait_seconds"] = Seconds(RequestViews.DmWait),
                ["restart_limit_seconds"] = Seconds(RequestViews.Waits.RestartLimit)
            }));
        }

        // The labels of the bot's events, levels, jobs and their results, each job's schedule in words from the cron the
        // file gives for it, the words banner 4 tells unsigned refusals apart by, and the audit log's actions, targets,
        // outcomes and roles, each in the order the pages list them
        [Fact]
        public void LabelsAreTheDashboardsOwn()
        {
            var file = ContractFile.Load("bot-words-v1.json");

            ContractFile.Check(ContractFile.Differences("dashboard", file["dashboard"], new JsonObject
            {
                ["events"] = ContractFile.Array(EventWords.Kinds.Select(word => (JsonNode)new JsonObject { ["kind"] = word.Kind, ["label_hex"] = ContractFile.Hex(word.Label) })),
                ["routine_label_hex"] = ContractFile.Hex(EventWords.RoutineLabel),
                ["levels"] = ContractFile.Array(EventWords.Levels.Select(word => (JsonNode)new JsonObject { ["level"] = word.Kind, ["label_hex"] = ContractFile.Hex(word.Label) })),
                ["routine_level_label_hex"] = ContractFile.Hex(EventWords.LevelLabel(EventLevel.Warning, RoutineReconnect.Kind, RoutineReconnect.Detail)),
                ["jobs"] = ContractFile.Array(ContractFile.Objects(file["bot"]!["jobs"]).Select(job => (JsonNode)new JsonObject
                {
                    ["job"] = ContractFile.Word(job["job"]),
                    ["label_hex"] = ContractFile.Hex(JobWords.Name(ContractFile.Word(job["job"])!)),
                    ["schedule_hex"] = ContractFile.Hex(JobWords.Schedule(ContractFile.Word(job["cron"])!))
                })),
                ["job_results"] = ContractFile.Array(new string?[] { null }.Concat(JobResult.All)
                    .Select(result => (JsonNode)new JsonObject { ["result"] = result, ["label_hex"] = ContractFile.Hex(JobWords.Result(result)) })),
                ["unsigned_reasons_hex"] = ContractFile.Array(RequestBanners.UnsignedReasons.Select(ContractFile.Hex)),
                ["audit_actions"] = ContractFile.Array(AuditWords.Actions.Select(action => (JsonNode)new JsonObject { ["word"] = action.Word, ["label_hex"] = ContractFile.Hex(action.Label) })),
                ["audit_targets"] = ContractFile.Array(AuditWords.Targets.Select(target => (JsonNode)new JsonObject { ["word"] = target.Word, ["label_hex"] = ContractFile.Hex(target.Label) })),
                ["audit_outcomes"] = ContractFile.Array(AuditOutcome.All.SelectMany(outcome => new[] { null, AuditWords.RequestTarget }.Select(target => (JsonNode)new JsonObject
                {
                    ["outcome"] = outcome,
                    ["target"] = target,
                    ["label_hex"] = ContractFile.Hex(AuditWords.OutcomeLabel(outcome, target))
                }))),
                ["audit_roles"] = ContractFile.Array(AuditRole.All.Select(role => (JsonNode)new JsonObject { ["role"] = role, ["label_hex"] = ContractFile.Hex(AuditWords.RoleLabel(role)) }))
            }));

            // Every job the file gives the bot has a name of its own and its schedule in words
            Assert.All(ContractFile.Objects(file["bot"]!["jobs"]), job => Assert.NotNull(JobWords.Schedule(ContractFile.Word(job["cron"])!)));

            // Banner 4 looks for exactly the words the bot's side lists for a row it couldn't tell was signed: today's bot's,
            // and the earlier bots', which MinerBot.Tests holds to the bot's code
            Assert.Equal(file["bot"]!["unsigned_reasons_hex"]!.AsArray().Select(hex => ContractFile.Text(hex)!).Order(StringComparer.Ordinal),
                RequestBanners.UnsignedReasons.Order(StringComparer.Ordinal));
        }
    }
}
