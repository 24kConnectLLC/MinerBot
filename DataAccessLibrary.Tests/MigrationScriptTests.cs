using DataAccessLibrary.Migrations;
using MinerBot.Shared.Requests;
using System.Text.RegularExpressions;

namespace DataAccessLibrary.Tests
{
    // How migration files are read and split. No database is needed.
    public class MigrationScriptTests
    {
        static string WebsiteSchema() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "wordpress-tables.sql"));

        [Fact]
        public void SemicolonAtTheEndOfALineEndsAStatement()
        {
            var statements = MigrationScript.Split("""
                -- A comment that ends in a semicolon;
                CREATE TABLE IF NOT EXISTS a (
                  -- Another one;
                  note VARCHAR(10) NOT NULL DEFAULT 'x;y',
                  id INT NOT NULL
                );

                INSERT IGNORE INTO a (id) VALUES (1);
                """);

            Assert.Equal(
                ["CREATE TABLE IF NOT EXISTS a (\n  note VARCHAR(10) NOT NULL DEFAULT 'x;y',\n  id INT NOT NULL\n)", "INSERT IGNORE INTO a (id) VALUES (1)"],
                statements);
        }

        [Fact]
        public void WindowsLineEndsSplitTheSame()
        {
            const string sql = "CREATE TABLE IF NOT EXISTS a (\n  id INT NOT NULL\n);\n\nCREATE TABLE IF NOT EXISTS b (id INT);\n";

            Assert.Equal(MigrationScript.Split(sql), MigrationScript.Split(sql.Replace("\n", "\r\n")));
            Assert.Equal(2, MigrationScript.Split(sql.Replace("\n", "\r\n")).Count);
        }

        [Theory]
        [InlineData("CREATE TABLE IF NOT EXISTS a (id INT)")]
        [InlineData("CREATE TABLE IF NOT EXISTS a (id INT);\nCREATE TABLE IF NOT EXISTS b (id INT)")]
        [InlineData("CREATE TABLE IF NOT EXISTS a (id INT); -- a comment after it")]
        [InlineData("")]
        [InlineData("-- Only a comment;\n\n")]
        [InlineData(";")]
        public void SqlThatDoesNotEndRightIsRefused(string sql)
        {
            Assert.Throws<FormatException>(() => MigrationScript.Split(sql));
        }

        // Taken over the text, so a Windows checkout and the Linux image agree
        [Fact]
        public void ChecksumIgnoresLineEndsAndAByteOrderMark()
        {
            const string sql = "CREATE TABLE IF NOT EXISTS a (\n  id INT NOT NULL\n);\n";
            var checksum = MigrationScript.Checksum(sql);

            Assert.Matches("^[0-9a-f]{64}$", checksum);
            Assert.Equal(checksum, MigrationScript.Checksum(sql.Replace("\n", "\r\n")));
            Assert.Equal(checksum, MigrationScript.Checksum((char)0xFEFF + sql));
            Assert.NotEqual(checksum, MigrationScript.Checksum(sql.Replace("INT", "INU")));
            Assert.NotEqual(checksum, MigrationScript.Checksum(sql + " "));
        }

        // The runner applies everything newer than the database's newest, so a gap or a repeat would skip a file
        [Fact]
        public void EmbeddedMigrationsRunFromOneWithoutGaps()
        {
            var migrations = MigrationScript.Embedded();

            Assert.NotEmpty(migrations);
            Assert.Equal(Enumerable.Range(1, migrations.Count), migrations.Select(migration => migration.Version));
            Assert.All(migrations, migration => Assert.Matches($"^{migration.Version:0000}_[a-z0-9_]+$", migration.Name));
        }

        // Every file a database may have run, with its checksum. A database that ran a file refuses it once it changes,
        // even in a comment, and that would only show when a deploy stopped, so here it fails the build. A new migration
        // joins the list in the pull request that adds it. Change a checksum here only for a file that has never run
        // anywhere, or for one that stopped partway and is fixed from the statement that stopped onwards.
        static readonly Dictionary<string, string> Checksums = new()
        {
            ["0001_core"] = "71cf66af93eaa830b8ceebda61d5341971cbc4c82fbf37107149334574454aed",
            ["0002_bot_status"] = "57cde1d9086d53d5d69c3009c3741e8ef126b3842ce57057b4830b54b199e597",
            ["0003_guilds"] = "25b0b8bd493209061734510450bd598124afd5dedc21571e0a58df0c97b6a285",
            ["0004_bot_requests"] = "ac9003787d6b2ffded792ad9832af4c90ae0494ccd922e25c32e5a945f674a62",
            ["0005_posting"] = "e66550e18d60662b969a3875b883aae88a604215ac45deac023e0f962045d22a",
            ["0006_request_signer"] = "1cfd4368d8b305d906d97db1f69fa51144406f2dde63ee30a827cd76cf4321cc"
        };

        [Fact]
        public void MigrationsNeverChangeOnceWritten()
        {
            var migrations = MigrationScript.Embedded();

            Assert.All(migrations, migration =>
            {
                Assert.True(Checksums.TryGetValue(migration.Name, out var checksum), $"Add {migration.Name} to the list of checksums: {migration.Checksum}");
                Assert.True(checksum == migration.Checksum,
                    $"{migration.Name} changed, and a database that ran it would refuse it. Put it back as it was and add a new migration. Its checksum is now {migration.Checksum}");
            });

            Assert.Equal(Checksums.Keys.Order(), migrations.Select(migration => migration.Name).Order());
        }

        // What the Sessions page compares MinerBot's database with: every file built in, in the order they run, by its
        // number, name and checksum, which are the ones above
        [Fact]
        public void ExpectedIsTheEmbeddedFiles()
        {
            var expected = DatabaseMigrations.Expected();

            Assert.Equal(MigrationScript.Embedded().Select(migration => new MigrationInfo(migration.Version, migration.Name, migration.Checksum)), expected);
            Assert.Equal(Enumerable.Range(1, Checksums.Count), expected.Select(migration => migration.Version));
            Assert.Equal(Checksums.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)),
                expected.Select(migration => (migration.Name, migration.Checksum)));
        }

        // The project builds in every file of the Migrations folder, so one named the wrong way is refused rather than
        // shipped and never run
        [Theory]
        [InlineData("Migrations/0002_Bot_Status.sql")]
        [InlineData("Migrations/0002-bot-status.sql")]
        [InlineData("Migrations/002_bot_status.sql")]
        [InlineData("Migrations/0002_bot_status.SQL")]
        [InlineData("Migrations/0002_bot_status.sql.txt")]
        [InlineData("Migrations/README.md")]
        public void MisnamedMigrationIsRefused(string resource)
        {
            var refused = Assert.Throws<InvalidOperationException>(() => MigrationScript.Load(
                ["Migrations/0001_core.sql", resource], _ => "CREATE TABLE IF NOT EXISTS a (id INT);"));

            Assert.StartsWith(resource, refused.Message);
        }

        [Fact]
        public void OnlyTheMigrationsFolderIsRead()
        {
            var migrations = MigrationScript.Load(
                ["Migrations/0002_second.sql", "DataAccessLibrary.Strings.resources", "Other/0003_third.sql", "Migrations/0001_first.sql"],
                resource => $"-- {resource}\nCREATE TABLE IF NOT EXISTS a (id INT);");

            Assert.Equal(["0001_first", "0002_second"], migrations.Select(migration => migration.Name));
            Assert.Equal("-- Migrations/0001_first.sql\nCREATE TABLE IF NOT EXISTS a (id INT);", migrations[0].Sql);
        }

        // Every file in the folder was built in and read as a migration
        [Fact]
        public void EveryEmbeddedFileIsAMigration()
        {
            var resources = typeof(MigrationScript).Assembly.GetManifestResourceNames().Where(resource => resource.StartsWith("Migrations/", StringComparison.Ordinal));

            Assert.Equal(resources.Order(), MigrationScript.Embedded().Select(migration => $"Migrations/{migration.Name}.sql").Order());
        }

        // MariaDB commits each statement that changes a table as it goes, so a file that stopped halfway runs again from the top
        [Fact]
        public void EveryEmbeddedStatementIsSafeToRunAgain()
        {
            var safe = new Regex(@"^(CREATE TABLE IF NOT EXISTS|CREATE INDEX IF NOT EXISTS|ALTER TABLE \S+ ADD COLUMN IF NOT EXISTS|ALTER TABLE \S+ ADD INDEX IF NOT EXISTS|INSERT IGNORE)\s");

            Assert.All(MigrationScript.Embedded().SelectMany(migration => migration.Statements), statement =>
                Assert.True(safe.IsMatch(statement), $"This statement isn't safe to run again: {statement[..Math.Min(80, statement.Length)]}"));
        }

        // The other tables of the plan come with the pull request that first uses them
        [Fact]
        public void FirstMigrationCreatesOnlyThePlannedTables()
        {
            var first = MigrationScript.Embedded()[0];

            Assert.Equal("0001_core", first.Name);
            Assert.Equal(["audit_log", "dashboard_sessions", "armor_reviews"], first.Statements.Select(TableName));
            Assert.All(first.Statements, statement =>
            {
                Assert.EndsWith("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_520_ci", statement);
                Assert.DoesNotContain("TIMESTAMP", statement);
                Assert.DoesNotContain("CHAR(36)", statement);
            });
        }

        // The bot's status and history. Its times are UTC values the code passes in, so no statement asks the server's
        // clock, which is US Eastern on the live server.
        [Fact]
        public void SecondMigrationCreatesTheStatusTables()
        {
            var second = MigrationScript.Embedded()[1];

            Assert.Equal("0002_bot_status", second.Name);
            Assert.Equal(["bot_status", "uptime_samples", "uptime_daily", "bot_events", "job_status", "job_runs"], second.Statements.Select(TableName));
            Assert.All(second.Statements, statement =>
            {
                Assert.EndsWith("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_520_ci", statement);
                Assert.DoesNotContain("TIMESTAMP", statement);
                Assert.DoesNotContain("CHAR(36)", statement);
                Assert.DoesNotContain("NOW(", statement);
                Assert.DoesNotContain("CURDATE", statement);
                Assert.DoesNotContain("CURRENT_", statement);
                Assert.DoesNotContain("DEFAULT", statement.Replace("DEFAULT CHARSET", ""));
            });
        }

        // The bot's copy of its servers, by the same rules as the status tables
        [Fact]
        public void ThirdMigrationCreatesTheGuildTables()
        {
            var third = MigrationScript.Embedded()[2];

            Assert.Equal("0003_guilds", third.Name);
            Assert.Equal(["guilds", "guild_channels", "guild_events", "guild_daily"], third.Statements.Select(TableName));
            Assert.All(third.Statements, statement =>
            {
                Assert.EndsWith("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_520_ci", statement);
                Assert.DoesNotContain("TIMESTAMP", statement);
                Assert.DoesNotContain("CHAR(36)", statement);
                Assert.DoesNotContain("NOW(", statement);
                Assert.DoesNotContain("CURDATE", statement);
                Assert.DoesNotContain("CURRENT_", statement);
                Assert.DoesNotContain("DEFAULT", statement.Replace("DEFAULT CHARSET", ""));
                Assert.DoesNotContain("FOREIGN KEY", statement);
            });
        }

        // The dashboard's requests to the bot and the bot's settings, by the same rules. No column has a default, because the
        // dashboard's login may name only a request's own columns, so every one the bot fills in must start NULL.
        [Fact]
        public void FourthMigrationCreatesTheRequestTables()
        {
            var fourth = MigrationScript.Embedded()[3];

            Assert.Equal("0004_bot_requests", fourth.Name);
            Assert.Equal(["bot_commands", "bot_settings"], fourth.Statements.Select(TableName));
            Assert.All(fourth.Statements, statement =>
            {
                Assert.EndsWith("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_520_ci", statement);
                Assert.DoesNotContain("TIMESTAMP", statement);
                Assert.DoesNotContain("CHAR(36)", statement);
                Assert.DoesNotContain("NOW(", statement);
                Assert.DoesNotContain("CURDATE", statement);
                Assert.DoesNotContain("CURRENT_", statement);
                Assert.DoesNotContain("DEFAULT", statement.Replace("DEFAULT CHARSET", ""));
                Assert.DoesNotContain("FOREIGN KEY", statement);
            });

            // The id is MariaDB's, and the bot's columns can be left out of the dashboard's INSERT
            var requests = fourth.Statements[0];
            Assert.Contains("id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT,", requests);

            foreach (var column in new[] { "state", "run_id", "claimed_at", "ended_at", "result", "result_number", "dm_state" })
                Assert.Matches($@"\n  {column} [A-Z]+(\(\d+\))?( UNSIGNED)? NULL,", requests);
        }

        // The switches, what the bot found and what each server is owed, its posts' log and status, the daily totals and the
        // lobby samples, by the same rules, then the one column the status row gains. No column has a default, so a write
        // that leaves one out fails rather than storing a value nobody chose.
        [Fact]
        public void FifthMigrationCreatesThePostingTables()
        {
            var fifth = MigrationScript.Embedded()[4];

            Assert.Equal("0005_posting", fifth.Name);
            Assert.Equal(["guild_settings", "notification_baseline", "notification_seen", "notification_queue", "notification_deliveries", "guild_delivery_status",
                "delivery_daily", "lobby_samples"], fifth.Statements.SkipLast(1).Select(TableName));
            Assert.All(fifth.Statements.SkipLast(1), statement =>
            {
                Assert.EndsWith("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_520_ci", statement);
                Assert.DoesNotContain("TIMESTAMP", statement);
                Assert.DoesNotContain("CHAR(36)", statement);
                Assert.DoesNotContain("NOW(", statement);
                Assert.DoesNotContain("CURDATE", statement);
                Assert.DoesNotContain("CURRENT_", statement);
                Assert.DoesNotContain("DEFAULT", statement.Replace("DEFAULT CHARSET", ""));
                Assert.DoesNotContain("FOREIGN KEY", statement);
            });

            Assert.Equal("ALTER TABLE bot_status ADD COLUMN IF NOT EXISTS posting_run_id BIGINT UNSIGNED NULL", fifth.Statements[^1]);

            // The submissions' floor and last try are kept with their source, and a lobby sample's counts are NULL when Steam
            // gave no answer
            Assert.Contains("\n  high_id BIGINT UNSIGNED NULL,", fifth.Statements[1]);
            Assert.Contains("\n  alerted_at DATETIME(3) NULL,", fifth.Statements[1]);
            Assert.DoesNotContain("reached_time", fifth.Sql);

            foreach (var count in new[] { "lobbies", "players", "slots", "current_lobbies", "current_players", "full_lobbies", "gamenight_lobbies", "official_lobbies" })
                Assert.Contains($"\n  {count} SMALLINT UNSIGNED NULL,", fifth.Statements[7]);
        }

        // The request table's one new column, the key that verified each request: no default, so the logins that add requests
        // name only their own columns and leave it NULL, and short enough for server or site
        [Fact]
        public void SixthMigrationAddsTheKeyThatVerifiedARequest()
        {
            var sixth = MigrationScript.Embedded()[5];

            Assert.Equal("0006_request_signer", sixth.Name);
            Assert.Equal(["ALTER TABLE bot_commands ADD COLUMN IF NOT EXISTS signed_with VARCHAR(6) NULL"], sixth.Statements);
            Assert.All(RequestSigners.All, signer => Assert.InRange(signer.Length, 1, 6));
        }

        // The website copies the migrations into its tests with each file's SHA-256, as it copies the contract files,
        // and its self-check holds their checksums to schema_version's, which MigrationScript takes of the text with LF
        // line ends (the spec's 3.8 and 3.8.1). So they keep LF in every checkout, as the contract files do, and a
        // copy's SHA-256 is its checksum above, whichever checkout it came from.
        [Fact]
        public void TheFilesTheWebsiteCopiesKeepLfInEveryCheckout()
        {
            var rules = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "gitattributes")).Select(line => line.Trim()).ToList();

            Assert.Contains("DataAccessLibrary/Migrations/*.sql text eol=lf", rules);
            Assert.Contains("MinerBot.Shared.Tests/Contracts/*.json text eol=lf", rules);
        }

        static string TableName(string statement) => Regex.Match(statement, @"^CREATE TABLE IF NOT EXISTS (\w+)").Groups[1].Value;

        // The database tests build the website's tables from this file: the three WordPress tables as the server gave them,
        // then the website feed's three as the website's own migration makes them
        [Fact]
        public void WebsiteSchemaFileSplitsIntoItsSixTables()
        {
            var statements = MigrationScript.Split(WebsiteSchema());

            Assert.Equal(["ihvph_armor_styles", "ihvph_blacklist", "ihvph_discord_servers", "mmh_feed_lobbies", "mmh_feed_maps", "mmh_feed_state"],
                statements.Select(statement => Regex.Match(statement, @"^CREATE TABLE (?:IF NOT EXISTS )?`?(\w+)`?").Groups[1].Value));
        }

        [Fact]
        public void LockNameFitsWhateverTheDatabase()
        {
            Assert.Equal("minerbot_migrations.minerbot_db", MigrationRunner.LockName("minerbot_db"));

            var first = MigrationRunner.LockName(new string('a', 64));
            var second = MigrationRunner.LockName(new string('a', 63) + "b");

            Assert.Equal(64, first.Length);
            Assert.StartsWith("minerbot_migrations.", first);
            Assert.NotEqual(first, second);
        }
    }
}
