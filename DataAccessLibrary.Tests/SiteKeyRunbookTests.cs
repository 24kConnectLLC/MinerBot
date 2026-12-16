using System.Text.RegularExpressions;

namespace DataAccessLibrary.Tests
{
    // The runbooks' way to cut the website off. The bot takes a row that any key it holds verifies, and names the
    // server's when both do, so while bot.env's SITE_REQUEST_SIGNING_KEY is the same key as its REQUEST_SIGNING_KEY,
    // emptying the website's line leaves that key the server's: a row signed with it still passes, recorded as signed
    // with the server's key, and the owner's direct message names the server's key. ./status.sh --check says the key is
    // held twice only while the line holds it, so each runbook sends the owner to the check before the line is emptied,
    // and to the server key's rotation when the check says so. The owner's direct messages say the same of that key, in
    // the bot's words that each runbook quotes, from the keys the bot ran with, so they still say it once the line has
    // changed, as after a first try at the cut-off: each runbook rotates the server's key on those words alone too.
    // RequestWorkerTests, which can see the bot, holds each quote to the words its messages say. The bot reads bot.env only
    // when its container is created, so each cut-off recreates it after the line is emptied. The test project copies both
    // runbooks and status.sh into its output's deploy folder.
    public class SiteKeyRunbookTests
    {
        const string RecreateTheBot = "docker compose up -d --no-build --no-deps --force-recreate bot";

        // README.txt's situation and the lines under it, or README.md's bullet that cuts the website off, as one line
        static string Step(string runbook)
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", runbook)).Replace("\r\n", "\n");
            var steps = runbook == "README.txt"
                ? Regex.Matches(text, @"^  The website's request-signing key is suspected leaked.*\n(?:      .*\n)+", RegexOptions.Multiline)
                : Regex.Matches(text, @"^- .*\n(?:  .*\n)*", RegexOptions.Multiline);
            var step = Assert.Single(steps, match => match.Value.Contains("SITE_REQUEST_SIGNING_KEY") && Regex.IsMatch(match.Value, @"\b(?:cut the website off|suspected leaked)\b"));

            return Regex.Replace(step.Value.Replace("`", ""), @"\s+", " ");
        }

        // Where the step empties the website's key, and where after that it recreates the bot, or -1: the cut-off takes from
        // that recreate on.
        static (Match Emptied, int Recreated) EmptiedThenRecreated(string step)
        {
            var emptied = Regex.Match(step, @"\b[Ee]mpty (?:its line|SITE_REQUEST_SIGNING_KEY)\b");

            return (emptied, emptied.Success ? step.IndexOf(RecreateTheBot, emptied.Index, StringComparison.Ordinal) : -1);
        }

        [Theory]
        [InlineData("README.md")]
        [InlineData("README.txt")]
        public void CuttingTheWebsiteOffLooksForTheKeyHeldTwiceFirst(string runbook)
        {
            var step = Step(runbook);
            var (emptied, recreated) = EmptiedThenRecreated(step);
            var check = step.IndexOf("./status.sh --check", StringComparison.Ordinal);

            Assert.True(emptied.Success, $"{runbook}'s way to cut the website off doesn't empty its key: {step}");
            Assert.True(check >= 0 && check < emptied.Index, $"{runbook} doesn't send the owner to ./status.sh --check before the website's key is emptied: {step}");
            Assert.Matches(@"\bsame key as (?:its )?REQUEST_SIGNING_KEY\b", step);
            Assert.Contains("./setup-dashboard.sh --no-questions --rotate-request-key", step);
            Assert.Contains("or the owner's direct messages have said the server's key \"is the site's key too\"", step);
            Assert.True(recreated > emptied.Index,
                $"{runbook} doesn't recreate the bot after the website's key is emptied, so the bot would keep the key it was made with: {step}");
        }

        // A cut-off that didn't take leaves the website's key valid while the owner believes it gone: the recreate skipped or
        // failed, or an emptied line above the one Compose reads, which Compose and status.sh both take the last of. So
        // each runbook ends the cut-off with what ./status.sh must then say, in status.sh's own words, and --check clean of
        // both keys' lines. The check comes after the recreate that follows the emptying: until then the bot runs with the
        // key it was made with. And it says what a check that doesn't pass means, and where to look, since that's when the
        // owner most needs the next step.
        [Theory]
        [InlineData("README.md")]
        [InlineData("README.txt")]
        public void CuttingTheWebsiteOffEndsWithACheck(string runbook)
        {
            const string none = "Site request key: none in bot.env, so the bot takes no requests from the website";
            var step = Step(runbook);
            var recreated = EmptiedThenRecreated(step).Recreated;
            var check = step.IndexOf("Check: ./status.sh says \"" + none + "\"", StringComparison.Ordinal);
            var status = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", "status.sh"));

            Assert.True(recreated >= 0, $"{runbook}'s way to cut the website off doesn't recreate the bot after emptying its key: {step}");
            Assert.True(check > recreated, $"{runbook}'s way to cut the website off doesn't end with a check of ./status.sh after the bot's recreate: {step}");
            Assert.True(step.IndexOf("./status.sh --check has no line about either request-signing key", check, StringComparison.Ordinal) > check,
                $"{runbook}'s check after cutting the website off doesn't hold ./status.sh --check clean of the keys: {step}");
            Assert.Contains($"echo \"{none}\"", status);

            var otherwise = step.IndexOf("Anything else means the cut-off didn't take", check, StringComparison.Ordinal);
            Assert.True(otherwise > check, $"{runbook}'s check after cutting the website off doesn't say what it means when it doesn't pass: {step}");
            Assert.Contains("look at every line of bot.env that names SITE_REQUEST_SIGNING_KEY", step[otherwise..]);
        }

        // README.txt's way to cut off a leaked server key, the rotation, leaves the website's copy when bot.env holds one key
        // as both. The owner's direct messages then say the server's key "is the site's key too", and the entry sends the
        // owner to the website's, which rotates the server's key as well as emptying the website's.
        [Fact]
        public void ALeakedKeyHeldAsBothIsCutOffByTheWebsitesEntry()
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", "README.txt")).Replace("\r\n", "\n");
            var entry = Assert.Single(Regex.Matches(text, @"^  The request-signing key is suspected leaked.*\n(?:      .*\n)+", RegexOptions.Multiline));
            var said = Regex.Replace(entry.Value, @"\s+", " ");

            Assert.Contains("the owner's direct messages say the server's key \"is the site's key too\"", said);
            Assert.Contains("follow the website's entry below", said);
            Assert.True(text.IndexOf("\n  The website's request-signing key is suspected leaked", entry.Index, StringComparison.Ordinal) > entry.Index,
                "README.txt's entry for the website's key isn't below the server key's");
        }

        // The rotation alone erases what ./status.sh --check had: once bot.env's REQUEST_SIGNING_KEY is new, the leaked key
        // left as the website's is unlike it, and --check is silent. The owner may hold no direct message in the third
        // wording, so each runbook's way to rotate a leaked server key has --check looked at first, for the key held twice,
        // and sends that key to the website's cut-off, which rotates the server's key too.
        [Theory]
        [InlineData("README.md")]
        [InlineData("README.txt")]
        public void ALeakedServerKeyIsLookedForAsTheWebsitesFirst(string runbook)
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", runbook)).Replace("\r\n", "\n");
            var entry = runbook == "README.txt"
                ? Assert.Single(Regex.Matches(text, @"^  The request-signing key is suspected leaked.*\n(?:      .*\n)+", RegexOptions.Multiline))
                : Assert.Single(Regex.Matches(text, @"^- To rotate it\b.*\n(?:  .*\n)*", RegexOptions.Multiline));
            var said = Regex.Replace(entry.Value.Replace("`", ""), @"\s+", " ");
            var check = said.IndexOf("./status.sh --check", StringComparison.Ordinal);
            var rotate = said.IndexOf("./setup-dashboard.sh --no-questions --rotate-request-key", StringComparison.Ordinal);

            Assert.True(check >= 0 && rotate > check, $"{runbook}'s way to rotate a leaked server key doesn't look at ./status.sh --check before the rotation: {said}");
            Assert.Matches(@"\bsame key as (?:its )?REQUEST_SIGNING_KEY\b", said);
            Assert.Contains("the owner's direct messages say the server's key \"is the site's key too\"", said);
            Assert.Matches(@"\bwebsite's (?:entry|cut-off) below\b", said);
        }

        // README.md's table of what to do when a setting changes is where an owner may look first. Its row for a leaked
        // request-signing key starts with --check, as README.txt's entry does, so the rotation, which would erase what
        // --check can see, isn't the first thing it says to run.
        [Fact]
        public void TheSettingsTableLooksForTheKeyHeldTwiceBeforeTheRotation()
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", "README.md")).Replace("\r\n", "\n");
            var row = Assert.Single(Regex.Matches(text, @"^\| The request-signing key is suspected leaked\b.*$", RegexOptions.Multiline));
            var todo = row.Value.Replace("`", "").Split('|')[2];
            var check = todo.IndexOf("./status.sh --check", StringComparison.Ordinal);
            var rotate = todo.IndexOf("./setup-dashboard.sh --no-questions --rotate-request-key", StringComparison.Ordinal);

            Assert.True(check >= 0 && rotate > check, $"README.md's row for a leaked request-signing key doesn't start with ./status.sh --check before the rotation: {todo}");
            Assert.Contains("website's cut-off", todo);
        }
    }
}
