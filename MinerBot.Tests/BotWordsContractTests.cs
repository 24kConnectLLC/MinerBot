using System.Reflection;
using System.Text.Json.Nodes;
using DataAccessLibrary.Posting;
using DataAccessLibrary.Status;
using Discord.WebSocket;
using MinerBot.Shared.Tests.Contracts;
using MinerBot_2._0.Attributes;
using MinerBot_2._0.Handlers;
using MinerBot_2._0.Models;
using MinerBot_2._0.Posting;
using MinerBot_2._0.Requests;
using MinerBot_2._0.Status;

namespace MinerBot.Tests
{
    // The bot's side of the contract files the website copies: the words it records about itself and the numbers the pages
    // state about it, held to MinerBot 2.0's own code, never to the dashboard's copies of them. A kind of event, a job or a
    // refusal the bot gains fails here until the files have it.
    public class BotWordsContractTests
    {
        static JsonNode Bot => ContractFile.Load("bot-words-v1.json")["bot"]!;

        // The reason's name in small letters, its words joined by _, such as too_long
        static string Reason(Rejection reason) =>
            string.Concat(reason.ToString().Select((letter, i) => char.IsUpper(letter) && i > 0 ? "_" + char.ToLowerInvariant(letter) : char.ToLowerInvariant(letter).ToString()));

        // The words the bot's request.rejected event gives one refused request, and a minute's count of them
        static string One(Rejection reason)
        {
            const string Start = "request 7 refused: ";
            var detail = RequestTexts.RejectedEvent(7, null, reason);

            Assert.StartsWith(Start, detail);
            return detail[Start.Length..];
        }

        static string Many(Rejection reason)
        {
            const string Start = "requests 7 to 9 refused: ", End = " (3 in one minute)";
            var detail = RequestTexts.RejectedEvents(7, 9, 3, reason);

            Assert.StartsWith(Start, detail);
            Assert.EndsWith(End, detail);
            return detail[Start.Length..^End.Length];
        }

        // Every kind of event the bot records, with its level; the one detail that makes a disconnect Discord's routine
        // reconnect, as the bot writes it for Discord's request; every job, found and named as JobHandler finds and names
        // them, with its cron; and the words a job's run ends with
        [Fact]
        public void EveryKindAndJobTheBotHasIsInTheFile()
        {
            var bot = Bot;
            var jobs = typeof(JobHandler).Assembly.GetTypes()
                .SelectMany(type => type.GetMethods())
                .Where(method => method.GetCustomAttribute<JobAttribute>() != null)
                .Select(method => (Job: JobHandler.NameOf(new Job { Name = method.Name, MethodInfo = method, Details = method.GetCustomAttribute<JobAttribute>()!, DeclaringType = method.DeclaringType! }),
                    method.GetCustomAttribute<JobAttribute>()!.Cron))
                .OrderBy(job => job.Job, StringComparer.Ordinal);

            ContractFile.Check(
            [
                .. ContractFile.Differences("events", bot["events"], ContractFile.Array(BotEvents.All.Order(StringComparer.Ordinal)
                    .Select(kind => (JsonNode)new JsonObject { ["kind"] = kind, ["level"] = BotEvents.LevelOf(kind) }))),
                .. ContractFile.Differences("routine_reconnect", bot["routine_reconnect"], new JsonObject
                {
                    ["kind"] = BotEvents.DiscordDisconnected,
                    ["detail"] = DiscordStatusHandler.Cause(new GatewayReconnectException("Discord's own words"))
                }),
                .. ContractFile.Differences("jobs", bot["jobs"], ContractFile.Array(jobs.Select(job => (JsonNode)new JsonObject { ["job"] = job.Job, ["cron"] = job.Cron }))),
                .. ContractFile.Differences("job_results", bot["job_results"], ContractFile.Array(JobResult.All.Order(StringComparer.Ordinal)))
            ]);

            // The routine reconnect the file names is the one the bot's history leaves out
            Assert.True(RoutineReconnect.Is(ContractFile.Word(bot["routine_reconnect"]!["kind"]), ContractFile.Word(bot["routine_reconnect"]!["detail"])));
        }

        // The words for a row in another form of the bots before port M2, which named the dashboard: a rollback can bring one
        // back, and the events they wrote stay in banner 4's day. Listed here, so the file's list can't lose them, or gain a
        // phrase no bot writes.
        static readonly string[] EarlierBotsUnsigned = ["the form the dashboard writes"];

        // Each reason the bot refuses a request for, in the words its event gives one request and a minute's count of them.
        // A row in another form and a signature that didn't match are the two the bot can't tell were signed with a key it
        // holds, which it tells the owner about: the words banner 4 looks for are in theirs, and in no other reason's. The
        // file's list of those words, on the bot's side, is today's and the earlier bots', and nothing else.
        [Fact]
        public void RefusalPhrasesAreTheBotsOwn()
        {
            var unsignedWords = Bot["unsigned_reasons_hex"]!.AsArray().Select(ContractFile.Text).ToList();
            var reasons = Enum.GetValues<Rejection>().OrderBy(Reason, StringComparer.Ordinal).ToList();

            ContractFile.Check(ContractFile.Differences("rejections", Bot["rejections"], ContractFile.Array(reasons.Select(reason => (JsonNode)new JsonObject
            {
                ["reason"] = Reason(reason),
                ["unsigned"] = reason is Rejection.Form or Rejection.Signature,
                ["one_hex"] = ContractFile.Hex(One(reason)),
                ["many_hex"] = ContractFile.Hex(Many(reason))
            }))));

            Assert.NotEmpty(unsignedWords);
            Assert.All(reasons, reason => Assert.All(new[] { One(reason), Many(reason) }, words =>
                Assert.True(unsignedWords.Exists(unsigned => words.Contains(unsigned!, StringComparison.Ordinal)) == (reason is Rejection.Form or Rejection.Signature),
                    $"Banner 4 reads the bot's words for {reason}, \"{words}\", the wrong way")));

            // Sorted, as the bot's lists are, and each phrase either today's or an earlier bot's, never both
            Assert.Equal(unsignedWords.Distinct().Order(StringComparer.Ordinal), unsignedWords);
            var today = new[] { Rejection.Form, Rejection.Signature }.SelectMany(reason => new[] { One(reason), Many(reason) }).ToList();
            Assert.All(unsignedWords, unsigned => Assert.True(
                today.Exists(words => words.Contains(unsigned!, StringComparison.Ordinal)) != EarlierBotsUnsigned.Contains(unsigned!),
                $"The file's list holds \"{unsigned}\", which is neither the bot's words today nor an earlier bot's listed here"));
            Assert.All(EarlierBotsUnsigned, earlier => Assert.Contains(earlier, unsignedWords));
        }

        // The numbers and words the pages state about the bot: how long after a start it takes a restart, how long a new
        // armor, map or lobby waits for a server, and the default status, in the bot's own words for it
        [Fact]
        public void TheNumbersThePagesStateAreTheBots()
        {
            var bot = ContractFile.Load("request-kinds-v1.json")["bot"];
            var status = "Playing " + BotPresence.DefaultGame;

            ContractFile.Check(ContractFile.Differences("bot", bot, new JsonObject
            {
                ["minimum_uptime_seconds"] = (int)RequestActions.MinimumUptime.TotalSeconds,
                ["give_up_after"] = ContractFile.Array(PostSource.Posted.Order(StringComparer.Ordinal).Select(source => (JsonNode)new JsonObject
                {
                    ["source"] = source,
                    ["seconds"] = (int)PostingLimits.GiveUpAfter(source).TotalSeconds
                })),
                ["default_status_hex"] = ContractFile.Hex(status)
            }));

            Assert.Equal(RequestTexts.StatusReset, $"The status is back to {status}.");
        }
    }
}
