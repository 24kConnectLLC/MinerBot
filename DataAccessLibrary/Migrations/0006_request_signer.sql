-- 0006_request_signer: which of the bot's two request-signing keys verified each request. The same rules as 0001_core:
-- a semicolon may only end a statement, comments sit on lines of their own, and every statement is safe to run again.

-- server for the server's key, which the dashboard and request.sh sign with, or site for the website's own key. Only the
-- bot writes it, when it records its verdict on a request whose signature passed, so a refused or expired request that
-- passed it names its key too. NULL for a request refused before its signature passed, and for every request an older
-- bot decided, which doesn't know the column. No DEFAULT: the logins that add requests name only their own eleven
-- columns, and may read this one but never write it.
ALTER TABLE bot_commands ADD COLUMN IF NOT EXISTS signed_with VARCHAR(6) NULL;
