using DataAccessLibrary.Requests.Models;
using MinerBot.Shared.Requests;

namespace MinerBot_2._0.Requests
{
    // What the checks found of a request: accepted, with its kind, or refused or expired, with the result for its row.
    // Rejected is set for the checks that mean the row isn't one signed for this bot, or one its signer and the bot don't
    // agree on, which have an event. SignedWith is the key that verified the signature, once it passed, which the row
    // records with the verdict.
    internal sealed record Verdict(RequestKind? Kind, string? State, string? Result, Rejection? Rejected, string? SignedWith = null)
    {
        public bool Accepted => State == null;
    }

    // The bot's request-signing keys, each null when it isn't set or can't be used: the server's, which the dashboard and
    // request.sh sign with, and the site's, which the website signs with
    internal sealed record RequestKeys(byte[]? Server, byte[]? Site)
    {
        public bool Any => Server != null || Site != null;
    }

    // The checks of a request before its limit and its kind's own conditions, in order, from the row, the bot's keys and
    // clock, and the request keys this run took. Nothing in a row is trusted until its signature passed, so a forged row
    // is refused as forged, whatever else is wrong with it, and its kind word isn't repeated. No refusal repeats the
    // request's own text.
    internal static class RequestChecks
    {
        // A request may be made this far past the bot's clock: the bot and the apps that write requests run on the host's
        internal static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

        // verify is RequestSigning.Verify, which a test may count
        public static Verdict Check(BotRequestRow row, RequestKeys keys, DateTime now, Func<string, bool> used,
            Func<byte[], RequestFields, byte[], bool>? verify = null)
        {
            verify ??= (key, signed, signature) => RequestSigning.Verify(key, signed, signature);

            // 0. The bot has a key
            if (!keys.Any)
                return Refused(RequestTexts.NoKey);

            // 1. The row is in the form signed requests take
            var fields = row.Fields();

            if (RequestRules.FormProblem(fields) != null || row.signature is not { Length: RequestSigning.SignatureLength })
                return Refused(RequestTexts.NotInForm, Rejection.Form);

            // 2. Its signature, against each key the bot has, each compared in a fixed time. Both are worked out whichever
            // matched, so the time a check takes doesn't say which key signed a row. The server's wins when both match, as
            // only one key held twice can, which status.sh --check reports.
            var byServer = keys.Server != null && verify(keys.Server, fields, row.signature);
            var bySite = keys.Site != null && verify(keys.Site, fields, row.signature);

            if (!byServer && !bySite)
                return Refused(RequestTexts.BadSignature, Rejection.Signature);

            var signer = byServer ? RequestSigners.Server : RequestSigners.Site;

            // 3. A key this run took, of a row deleted and written again
            if (used(row.request_key))
                return Refused(RequestTexts.AlreadyUsed, signer);

            // 4. The kind is on the list
            if (RequestKinds.Find(row.kind) is not { } kind)
                return Refused(RequestTexts.UnknownKind, signer, Rejection.Kind);

            // 5. The role may ask for it
            if (!kind.Allows(row.actor_role))
                return Refused(RequestTexts.RoleRefused(kind), signer, Rejection.Role, kind);

            // 6. It was made to last no longer than its kind allows, and not later than the bot's clock, so a signed row can't
            // be held back to use later
            if (!kind.FitsExpiry(row.created_at, row.expires_at))
                return Refused(RequestTexts.TooLong(kind), signer, Rejection.TooLong, kind);

            if (row.created_at > now + ClockSkew)
                return Refused(RequestTexts.FromTheFuture, signer, Rejection.Future, kind);

            // 7. It hasn't expired
            if (now >= row.expires_at)
                return new Verdict(kind, RequestStates.Expired, RequestTexts.Expired(row.expires_at), null, signer);

            // 8. Its server, channel and text fit its kind
            if (RequestRules.DetailsProblem(fields) is { } rule)
                return Refused(RequestTexts.DetailsDontFit(rule), signer, Rejection.Details, kind);

            return new Verdict(kind, null, null, null, signer);
        }

        static Verdict Refused(string result, Rejection? rejected = null) => new(null, RequestStates.Refused, result, rejected);

        static Verdict Refused(string result, string signer, Rejection? rejected = null, RequestKind? kind = null) =>
            new(kind, RequestStates.Refused, result, rejected, signer);
    }
}
