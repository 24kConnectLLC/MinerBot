using DataAccessLibrary.Requests.Models;
using MinerBot.Shared.Requests;
using System.Globalization;
using System.Text;

namespace MinerBot_2._0.Requests
{
    // Why the bot refused a row as one not signed for it, or one its signer and the bot don't agree on, for its
    // request.rejected event: the first of each reason in a minute is recorded at once, and the rest are counted into one
    // event at the minute's end
    public enum Rejection
    {
        Form,
        Signature,
        Kind,
        Role,
        TooLong,
        Future,
        Details
    }

    // Every text the request worker writes, in one place, in the bot's own words: the results it writes back to each row,
    // which the dashboard and the website's bot pages show, the details of its events, which Admins read, and the owner's
    // messages. Each is true whichever app wrote the request, the dashboard or the website, which these words call
    // MinerBot's staff pages. request.sh runs the dashboard's request code on the server and signs with the server's key,
    // as the dashboard does, so the owner's messages tell its requests apart only by who asked: request.sh on the server.
    // A result or an event never holds the request's own text, a name, or a library's message. The only text from
    // outside the bot goes in the owner's messages, in a code span, so Markdown and masked links in it show as they are.
    // Times are UTC.
    internal static class RequestTexts
    {
        // The checks, in their order

        // Neither key, or each in another form: requests.off and the bot's log say which, and so do status.sh's lines
        public const string NoKey = "The bot has no usable request-signing key, so it takes no requests. ./status.sh --check on the server says why.";

        public const string NotInForm = "This request isn't in the form MinerBot's staff pages write, so the bot didn't act on it.";

        // Checked against each key the bot holds, the server's and the site's, as the owner's message about it says
        public const string BadSignature = "This request's signature didn't match a key the bot holds, so the bot didn't act on it: the row was written or changed "
            + "without the key, or its writer and the bot hold different keys. ./status.sh --check on the server says which.";

        public const string AlreadyUsed = "This request was already used, so the bot didn't act on it again.";

        public const string UnknownKind = "The bot doesn't know this kind of request, so it didn't act on it.";

        public static string RoleRefused(RequestKind kind) => $"Only {kind.WhoMayAsk} can ask for this, so the bot didn't act on it.";

        public static string TooLong(RequestKind kind) => Text($"This request was made to last longer than this kind may ({kind.Expiry.TotalMinutes:0} minutes), so the bot didn't act on it.");

        public const string FromTheFuture = "This request was made later than the bot's clock says it is now, so the bot didn't act on it.";

        public static string Expired(DateTime expiresAt) => Text($"The bot saw this request only after it expired at {Time(expiresAt)} UTC, so it didn't act on it.");

        public static string DetailsDontFit(string rule) => $"This request's details don't fit its kind: {rule}. The bot didn't act on it.";

        // The limit, counted from the table, with when the oldest request it counted leaves the window
        public static string OverLimit(RequestKind kind, long count, DateTime oldest)
        {
            var window = kind.Window == TimeSpan.FromHours(1) ? "an hour"
                : kind.Window == TimeSpan.FromMinutes(1) ? "a minute"
                : Text($"every {kind.Window.TotalMinutes:0} minutes");
            var after = Time(oldest + kind.Window);

            return kind.Limit == 1
                ? Text($"The bot takes this at most once {window}{(kind.PerServer ? ", for each server" : "")}, and last took one at {Time(oldest)} UTC. Try again after {after} UTC.")
                : Text($"The bot takes this at most {kind.Limit} times {window}{(kind.PerServer ? ", for each server," : "")} and has taken {count} since {Time(oldest)} UTC. Try again after {after} UTC.");
        }

        public const string JobsDidntStart = "The bot's scheduled jobs didn't start, so no job can run now. The bot's log says why, and a restart tries again.";

        // A row that can't be read, or whose handling threw. The type only: a message can quote the row.
        public static string Unreadable(string type) => $"The bot couldn't read this request ({type}), so it didn't act on it.";

        public static string Unconfirmed(RequestKind? kind, DateTime? claimedAt) =>
            "MinerBot's database didn't confirm that the bot took this request, so the bot didn't act on it. " + AskAgain(kind, claimedAt);

        // A claim that landed counts toward its kind's limit, though the bot never acted on it, so a kind taken at most once in
        // its window says when another can be taken: the time the limit gives
        static string AskAgain(RequestKind? kind, DateTime? claimedAt) =>
            kind is { Limit: 1 } && claimedAt is { } at ? Text($"Ask again after {Time(at + kind.Window)} UTC.") : "Ask again.";

        public const string Interrupted = "The bot stopped while this ran, so it may or may not have happened.";

        // caches.clear

        public const string CachesCleared = "Cleared the armor-name and latest-maps caches.";

        // job.notifications and job.colors

        public static string JobName(RequestKind kind) => kind.Word == RequestKinds.JobColors ? "colour job" : "notification job";

        public static string JobRunning(string job) => $"The {job} is running now, so it wasn't started again.";

        public const string PausedNoRun = "Posts are paused, so the notification job didn't run. Resume posts first.";

        public const string PauseUnknownNoRun = "The bot hasn't read yet whether posts are paused, so the notification job didn't run. Try again in a minute.";

        public static string JobRan(string job, TimeSpan took, string? detail) =>
            detail == null ? Text($"The {job} ran in {Seconds(took)} s.") : Text($"The {job} ran in {Seconds(took)} s: {detail}.");

        public static string JobStillRunning(RequestKind kind) =>
            Text($"The {JobName(kind)} is still running after {kind.ActionLimit.TotalSeconds:0} seconds. The Bot page shows how its run ends.");

        public static string JobFailed(string job, TimeSpan took, string? detail) => Text($"The {job} failed after {Seconds(took)} s: {detail}.");

        // steam.renew

        public const string NothingToRenew = "Steam isn't logged on, so there's no token to renew. The Bot page says why.";

        public static string TokenRenewed(DateOnly? ends) => ends == null ? "Steam renewed the token." : Text($"Steam renewed the token, which now ends on {Date(ends.Value)}.");

        public static string TokenKept(DateOnly? ends) => ends == null ? "Steam kept the token." : Text($"Steam kept the token, which ends on {Date(ends.Value)}.");

        public static string TokenNotRenewed(string? type, DateOnly? ends) =>
            Text($"Steam didn't renew the token ({type}).{(ends == null ? "" : $" It still ends on {Date(ends.Value)}.")}");

        public const string TokenNotSaved = "MinerBot couldn't save its Steam token first, so it didn't ask Steam. The owner was sent why.";

        public static string RenewalUnanswered(RequestKind kind) => Text($"Steam didn't answer within {kind.ActionLimit.TotalSeconds:0} seconds, so the token may or may not have been renewed.");

        // posts.pause and posts.resume

        public static string AlreadyPaused(DateTime? since) =>
            since is { } at ? Text($"Posts are already paused, since {Time(at)} UTC on {at:yyyy-MM-dd}.") : "Posts are already paused.";

        public const string NotPaused = "Posts aren't paused.";

        public const string Paused = "Posts are paused. New armor, maps and lobbies wait, and go out at the resume unless they waited too long to be news.";

        public const string Resumed = "Posts are resumed. The next notification run, within 5 minutes, posts what waited, unless it waited too long to be news.";

        public static string PauseNotSaved(bool pausing) => $"MinerBot's database didn't take the change, so posts weren't {(pausing ? "paused" : "resumed")}.";

        public const string ChangeUnconfirmed = "MinerBot's database didn't confirm the change within 15 seconds. The bot reads it back and follows what it holds.";

        public const string ChangeAnswerLost = "MinerBot's database didn't confirm the change: the call failed before its answer came. The bot reads it back and follows what it holds.";

        // status.set

        public const string StatusSet = "The status text is set. Discord shows it while the bot is connected.";

        public const string StatusReset = "The status is back to Playing " + BotPresence.DefaultGame + ".";

        public const string StatusNotSaved = "MinerBot's database didn't take the change, so the status text wasn't changed.";

        // steam.reconnect

        public const string NothingToReconnect = "Steam isn't logged on, so there's nothing to reconnect: MinerBot is already trying to.";

        public const string SteamSigningIn = "A Steam sign-in is under way, so MinerBot doesn't reconnect now.";

        public static string SteamBack(TimeSpan after) => Text($"Steam disconnected and logged on again after {Seconds(after)} s.");

        public static string SteamNotBack(RequestKind kind) =>
            Text($"Steam disconnected, and MinerBot hasn't logged on again within {kind.ActionLimit.TotalSeconds:0} seconds. It keeps trying, and the Bot page shows when it does.");

        // A server and a channel, from the cache

        public const string NotInServer = "The bot isn't in that server.";

        public const string ServerUnavailable = "Discord reports that server unavailable, so the bot can't use it now.";

        public const string ServerNotSent = "Discord hasn't sent that server to the bot yet, so the bot can't use it now.";

        public const string NotATextChannel = "That channel isn't a text or announcement channel of that server.";

        public static string MissingPermissions(IEnumerable<string> names) => $"MinerBot can't post in that channel: it's missing {string.Join(", ", names)}.";

        // guild.test_message: the embed is fixed, so nothing from the request reaches the channel

        public const string TestTitle = "MinerBot test message";

        public const string TestDescription = "MinerBot can post in this channel. This test was sent from MinerBot's staff pages.";

        public const string TestMessageSent = "Sent a test message.";

        public static string TestMessageRefused(int code) => Text($"Discord refused the test message (error {code}).");

        public static string TestMessageUnanswered(RequestKind kind) =>
            Text($"Discord didn't answer within {kind.ActionLimit.TotalSeconds:0} seconds, so the test message may or may not have been sent.");

        // guild.refresh

        public static string Rewritten(DateTime at, int channels) => Text($"Rewrote the copy of this server and its channels at {Time(at)} UTC: {(channels == 1
            ? "1 text or announcement channel"
            : $"{channels} text and announcement channels")}.");

        public static string CopyNotTaken(string? problem) => $"MinerBot's database didn't take the copy ({problem}).";

        public const string LeftBeforeRewrite = "The bot left that server before its copy was rewritten.";

        public static string CopyNotRewritten(RequestKind kind) =>
            Text($"The copy wasn't rewritten within {kind.ActionLimit.TotalSeconds:0} seconds. The servers page shows when it last was.");

        // steam.lookup

        public static string LookedUp(uint account) => Text($"That link is account [U:1:{account}].");

        public const string NoSuchProfile = "Steam has no profile with that custom link.";

        public const string NotAPlayer = "Steam's answer for that link isn't an individual player's account.";

        // The type only: the message can hold the request, the Web API key included
        public static string LookupFailed(string type) => $"Steam didn't answer the lookup ({type}).";

        // guild.leave

        public const string Left = "Left the server. Discord then tells the bot, which deletes the server's channel settings, as when a server removes the bot.";

        public static string LeaveRefused(int code) => Text($"Discord refused to let the bot leave (error {code}).");

        public static string LeaveUnanswered(RequestKind kind) =>
            Text($"Discord didn't answer within {kind.ActionLimit.TotalSeconds:0} seconds, so the bot may or may not have left. The servers page shows which.");

        // The server's history, with the leave
        public static string LeftOnRequest(ulong id) => Text($"left on request {id}");

        // bot.restart

        public static string RestartTooSoon(TimeSpan up, DateTime after) =>
            Text($"The bot started {Seconds(up)} seconds ago, and restarts only from 5 minutes after a start, so a restart can't upset a deploy's checks. Try again after {Time(after)} UTC.");

        public const string RestartDuringNotifications = "The notification job is running, so MinerBot doesn't restart now. Try again in a minute.";

        public const string Restarting = "The bot is restarting. It's usually back within a minute.";

        public static string RestartNotSaved(RequestKind kind, DateTime claimedAt) => "The bot couldn't save the restart first, so it didn't restart. " + AskAgain(kind, claimedAt);

        // owner.signin_alert, which is a direct message itself

        public const string SigninSent = "The owner was sent a direct message about this sign-in.";

        // The failure's type with Discord's numbers, such as "HttpException, HTTP 403, Discord 50007", never its words
        public static string SigninFailed(string problem) => $"The direct message to the owner failed ({problem}).";

        public static string SigninUnanswered(RequestKind kind) =>
            Text($"The direct message to the owner didn't go within {kind.ActionLimit.TotalSeconds:0} seconds. It may still arrive.");

        // The owner's messages: who asked, by the name the writer had for them, in a code span, their Discord ID, and the key
        // that verified the request, so a request signed with a leaked key shows which key to cut off. sameKeys is the bot's
        // own finding that it holds one key as both, when the server's can't say which wrote a request. What the bot's
        // history keeps instead holds no name, no ID and no text, because Admins read it.

        public static string OwnerMessage(RequestKind kind, BotRequestRow row, string result, string? extra, bool sameKeys) =>
            Text($"{kind.Label}, asked for on MinerBot's staff pages by `{Name(row.actor_name)}` (Discord ID {row.actor_id}), request {row.id}{SignedWith(row.signed_with, sameKeys)}: {result}{extra}");

        public static string OwnerRecord(RequestKind kind, ulong id, string state) => Text($"request {id}: {kind.Label}, {state}");

        public static string ReasonExtra(string? reason) => Text($" The reason given: `{CodeSpan(reason, RequestRules.ReasonLimit, "no reason")}`.");

        public static string StatusExtra(string? text) => text == null ? "" : Text($" The status text: `{CodeSpan(text, RequestRules.StatusTextLimit, "no text")}`.");

        public static string ServerExtra(string? name, ulong guildId) => Text($" The server: `{CodeSpan(name, ServerNameLimit, "no name")}` (ID {guildId}).");

        // An earlier run verified it, with the keys this run holds too: a restart on request keeps the bot's container. The
        // key ends the sentence, as in the other messages, so nothing after it reads as said of the key.
        public static string ToldAfterRestart(BotRequestRow row, bool sameKeys) =>
            Text($"MinerBot restarted and is back, as `{Name(row.actor_name)}` (Discord ID {row.actor_id}) asked on MinerBot's staff pages (request {row.id}){SignedWith(row.signed_with, sameKeys)}. It couldn't tell you before it stopped.");

        public static string ToldAfterRestartRecord(ulong id) => Text($"request {id}: Restart the bot, told after the restart");

        // The time is the request's own, the sign-in's, and there's no address: the request takes no text at all. The words
        // fit a sign-in to the dashboard and the website letting staff into its bot pages alike.
        public static string SigninMessage(BotRequestRow row, bool sameKeys) =>
            Text($"Staff access: `{Name(row.actor_name)}` (Discord ID {row.actor_id}) was let into MinerBot's staff pages as {(row.actor_role == RequestRoles.Owner ? "Owner" : "Admin")} at {row.created_at:HH:mm} UTC on {row.created_at:yyyy-MM-dd} (request {row.id}){SignedWith(row.signed_with, sameKeys)}. If that wasn't them, take away their access and check the bot audit log.");

        public static string SigninRecord(ulong id) => Text($"request {id}: a sign-in to the staff pages");

        // Which key verified the request, as the owner's messages say it. Nothing for none, or for a word a later bot wrote.
        // One key held as both verifies as the server's, and then the website may have signed it too, so the message names
        // every writer rather than the dashboard and request.sh alone: after a leak of either copy, both must be cut off.
        static string SignedWith(string? signer, bool sameKeys) => signer switch
        {
            RequestSigners.Site => ", signed with the site's key",
            RequestSigners.Server when sameKeys => ", signed with the server's key, which is the site's key too (the dashboard, request.sh or the website)",
            RequestSigners.Server => ", signed with the server's key (the dashboard or request.sh)",
            _ => ""
        };

        // A row not signed for this bot. One in another form, or one that can't be read, was never checked against a key,
        // and a writer on another key still writes the form, so only a signature that doesn't match has two causes: a writer
        // without the key, or one on a key the bot doesn't hold or can't use, as BadSignature says, which is so after a key
        // changed and the bot wasn't recreated, and also while one of the bot's two keys is empty or in another form.
        public static string RejectionMessage(ulong id, Rejection reason) => reason == Rejection.Form
            ? Text($"MinerBot refused request {id}: it isn't in the form MinerBot's staff pages write, so something else wrote it. Further refusals within the hour aren't sent; the Bot page lists every one.")
            : Text($"MinerBot refused request {id}: its signature didn't match a key the bot holds. Either something without the key wrote it, or its writer and the bot hold different keys, as when a key changed and the bot wasn't recreated. ./status.sh --check on the server says which. Further refusals within the hour aren't sent; the Bot page lists every one.");

        public static string RejectionRecord(ulong id, Rejection reason) =>
            Text($"request {id}: refused, {(reason == Rejection.Form ? "not in the staff pages' form" : "its signature didn't match")}");

        // Events, with request numbers, and a kind only once the signature passed

        public static string RejectedEvent(ulong id, string? kind, Rejection reason) =>
            Text($"request {id}{(kind == null ? "" : $" ({kind})")} refused: {One(reason)}");

        public static string RejectedEvents(ulong first, ulong last, int count, Rejection reason) =>
            Text($"requests {first} to {last} refused: {Many(reason)} ({count} in one minute)");

        // Neither key can be used, in words that follow "it found that", with each key's problem and never its value
        public static string RequestsOff(string serverProblem, string siteProblem) =>
            $"neither request-signing key is usable (the server's {serverProblem}, and the site's {siteProblem}), so the bot acts on no request";

        public static string InterruptedEvent(ulong id, string kind) => Text($"request {id} ({kind}) was running when the bot stopped, so it may or may not have happened");

        public static string ByRequest(ulong id) => Text($"by request {id}");

        public static string StillPaused(DateTime? since, ulong? id) =>
            "still paused" + (since is { } at ? Text($" since {at:yyyy-MM-dd HH:mm:ss} UTC") : "") + (id is { } request ? Text($", by request {request}") : "");

        static string One(Rejection reason) => reason switch
        {
            Rejection.Form => "it isn't in the form MinerBot's staff pages write",
            Rejection.Signature => "its signature didn't match",
            Rejection.Kind => "its kind isn't on the bot's list",
            Rejection.Role => "its role may not ask for its kind",
            Rejection.TooLong => "it was made to last longer than its kind may",
            Rejection.Future => "it was made later than the bot's clock says it is now",
            _ => "its details don't fit its kind"
        };

        static string Many(Rejection reason) => reason switch
        {
            Rejection.Form => "they aren't in the form MinerBot's staff pages write",
            Rejection.Signature => "their signature didn't match",
            Rejection.Kind => "their kind isn't on the bot's list",
            Rejection.Role => "their role may not ask for their kind",
            Rejection.TooLong => "they were made to last longer than their kind may",
            Rejection.Future => "they were made later than the bot's clock says it is now",
            _ => "their details don't fit their kind"
        };

        // The longest name Discord gives a server
        const int ServerNameLimit = 100;

        // The name the writer had for who asked, shortened for a message
        const int NameLimit = 32;

        static string Name(string? name) => CodeSpan(name, NameLimit, "no name");

        // Text from outside the bot, for inside a code span: no backticks, control or format characters, or line breaks, so
        // it can't end the span, break the line, or turn around, with runs of white space made one, and cut to the limit's
        // code points with "…". What's left of nothing is the empty text given.
        internal static string CodeSpan(string? text, int limit, string empty)
        {
            var kept = new List<Rune>();
            var space = false;

            foreach (var rune in (text ?? "").EnumerateRunes())
            {
                var category = Rune.GetUnicodeCategory(rune);

                if (rune.Value == '`' || Rune.IsControl(rune) || category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                    continue;

                if (Rune.IsWhiteSpace(rune))
                {
                    space = kept.Count > 0;
                    continue;
                }

                if (space)
                    kept.Add(new Rune(' '));

                space = false;
                kept.Add(rune);
            }

            if (kept.Count == 0)
                return empty;

            if (kept.Count > limit)
                kept = [.. kept.Take(limit - 1), new Rune('…')];

            return string.Concat(kept.Select(rune => rune.ToString()));
        }

        static string Time(DateTime time) => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        static string Seconds(TimeSpan time) => Math.Max(0, time.TotalSeconds).ToString("0", CultureInfo.InvariantCulture);

        static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
