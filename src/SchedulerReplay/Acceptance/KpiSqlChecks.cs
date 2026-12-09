using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.Acceptance;

internal static class KpiSqlChecks
{
    public static async Task RunAsync(string connectionString)
    {
        var translation = BaselineKpiSql.Definitions["K_RSP_FRT_2H_PCT"];
        var rows = new List<TicketRow>();
        // Include the known two-hour boundary, midnight crossings, and a leap day.
        var starts = new[]
        {
            new DateTime(2026, 9, 23, 17, 20, 0),
            new DateTime(2026, 10, 10, 0, 0, 0),
            new DateTime(2026, 11, 10, 23, 30, 0),
            new DateTime(2024, 2, 29, 12, 0, 0)
        };
        foreach (var start in starts)
        {
            var offsets = new[] { 7200, 7199, 7201 };
            for (var i = 0; i < offsets.Length; i++)
            {
                var created = start.AddDays(i * 2);
                rows.Add(new(Format(created), Format(created.AddSeconds(offsets[i])), "T_RSP"));
            }
        }
        rows.Add(new("2026-09-23 17:20:00", null, "T_RSP"));
        rows.Add(new("2026-09-23 17:20:00", "2026-09-23 17:21:00", "T_CMP"));

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        await using (var create = sqlite.CreateCommand())
        {
            create.CommandText = "CREATE TABLE ticket_fact (created_at TEXT, first_response_at TEXT, team_id TEXT)";
            await create.ExecuteNonQueryAsync();
        }
        foreach (var row in rows)
        {
            await using var insert = sqlite.CreateCommand();
            insert.CommandText = "INSERT INTO ticket_fact VALUES ($created, $response, $team)";
            insert.Parameters.AddWithValue("$created", row.CreatedAt);
            insert.Parameters.AddWithValue("$response", (object?)row.FirstResponseAt ?? DBNull.Value);
            insert.Parameters.AddWithValue("$team", row.TeamId);
            await insert.ExecuteNonQueryAsync();
        }
        var expected = new Dictionary<DateOnly, decimal>();
        await using (var command = sqlite.CreateCommand())
        {
            command.CommandText = translation.ReferenceSql;
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                expected.Add(DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Convert.ToDecimal(reader.GetValue(1), CultureInfo.InvariantCulture));
            }
        }
        await using var postgres = new NpgsqlConnection(connectionString);
        await postgres.OpenAsync();
        await using var transaction = await postgres.BeginTransactionAsync();
        await using (var settings = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'Asia/Tehran'", postgres, transaction))
        {
            await settings.ExecuteNonQueryAsync();
        }

        var actual = new Dictionary<DateOnly, decimal>();
        await using (var command = new NpgsqlCommand("""
            WITH ticket_fact AS (
              SELECT * FROM jsonb_to_recordset(CAST(@rows AS jsonb)) AS t(
                created_at timestamp without time zone,
                first_response_at timestamp without time zone, team_id text)
            )
            """ + "\n" + translation.PostgreSql, postgres, transaction))
        {
            command.Parameters.AddWithValue("rows", JsonSerializer.Serialize(rows));
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                actual.Add(reader.GetFieldValue<DateOnly>(0), reader.GetDecimal(1));
            }
        }
        if (expected.Count != 12 || actual.Count != expected.Count ||
            expected[new DateOnly(2026, 9, 23)] != 0 ||
            expected.Any(point => !actual.TryGetValue(point.Key, out var value) || value != point.Value))
        {
            throw new InvalidDataException("Two-hour KPI boundary translation differs from SQLite.");
        }

        Console.WriteLine("PASS KPI two-hour boundaries: 12 PostgreSQL/SQLite cases; null and team filters");

        var revenueTranslation = BaselineKpiSql.Definitions["K_ORG_NET_REV"];
        var revenueDefinition = new KpiDefinition("fixture", "K_ORG_NET_REV", "ORG", "Revenue", "million_toman",
            1, "", null, null, null, 0, null, "M01", 1,
            revenueTranslation.ReferenceSql, revenueTranslation.PostgreSql,
            revenueTranslation.Dependencies, revenueTranslation.Window, "fixture");
        var exactSql = PeriodRevenueSql.Resolve(revenueDefinition)
            ?? throw new InvalidDataException("Registered revenue query missing.");
        const string revenueFixture = """
            WITH revenue_daily(d,b2c,b2b,marketplace) AS (
                VALUES (date '2026-09-24', 1040000::numeric, 0::numeric, 0::numeric),
                       (date '2026-09-25', 1040000::numeric, 0::numeric, 0::numeric),
                       (date '2026-09-26', -50000::numeric, 0::numeric, 0::numeric)
            )
            """;
        await using var exactRevenue = new NpgsqlCommand(revenueFixture + "\n" + exactSql, postgres, transaction);
        await using var roundedRevenue = new NpgsqlCommand(revenueFixture + "\n" + revenueDefinition.PostgreSql,
            postgres, transaction);
        var exactAmounts = await ReadAsync(exactRevenue);
        var roundedAmounts = await ReadAsync(roundedRevenue);
        if (exactAmounts.Length != 3 || exactAmounts[0].Value != 1040000m ||
            PeriodRevenueSql.ToMillions(exactAmounts.Take(2).Sum(point => point.Value!.Value)) != 2.1m ||
            roundedAmounts.Take(2).Sum(point => point.Value!.Value) != 2.0m ||
            PeriodRevenueSql.ToMillions(exactAmounts[2].Value!.Value) != -0.1m ||
            PeriodRevenueSql.Resolve(revenueDefinition with { PostgreSql = "SELECT 1" }) is not null)
        {
            throw new InvalidDataException("Exact period revenue must round only after summing and refuse unknown SQL.");
        }
        Console.WriteLine("PASS Exact period revenue: rounding after aggregation, negative refunds and registered SQL binding.");

        var rateTranslation = BaselineKpiSql.Definitions["K_ORG_ONTIME"];
        var rateDefinition = revenueDefinition with
        {
            KpiId = "K_ORG_ONTIME", ReferenceSql = rateTranslation.ReferenceSql,
            PostgreSql = rateTranslation.PostgreSql, Dependencies = rateTranslation.Dependencies,
            Window = rateTranslation.Window
        };
        var periodSql = PeriodPopulationSql.Resolve(rateDefinition)
            ?? throw new InvalidDataException("Population query missing.");
        const string populationFixture = """
            WITH cal(d) AS (VALUES (date '2026-09-24'),(date '2026-09-25')),
            order_fact(delivered_at,promised_by) AS (
                VALUES (timestamp '2026-09-24 12:00',timestamp '2026-09-24 13:00'),
                       (timestamp '2026-09-25 12:00',timestamp '2026-09-25 11:00'),
                       (timestamp '2026-09-25 13:00',timestamp '2026-09-25 12:00'),
                       (timestamp '2026-09-25 14:00',timestamp '2026-09-25 13:00')
            )
            """;
        await using (var population = new NpgsqlCommand(populationFixture + ",\n" + periodSql[5..], postgres, transaction))
        await using (var result = await population.ExecuteReaderAsync())
        {
            var seen = false;
            while (await result.ReadAsync())
            {
                if (result.GetFieldValue<DateOnly>(0) == new DateOnly(2026, 9, 24) &&
                    result.GetFieldValue<DateOnly>(1) == new DateOnly(2026, 9, 25))
                {
                    seen = result.GetDecimal(3) == 25m;
                }
            }
            if (!seen)
            {
                throw new InvalidDataException("Period rate must use the full population, not daily mean 50%.");
            }
        }
        Console.WriteLine("PASS Population-weighted period rate uses all four orders.");
        const string thirtyDayPopulation = """
            WITH cal(d) AS (SELECT date '2026-09-01'+n FROM generate_series(0,29) n),
            order_fact(delivered_at,promised_by) AS (
                SELECT d+time '12:00',d+CASE WHEN d<date '2026-09-16' THEN time '13:00' ELSE time '11:00' END
                FROM cal
            )
            """;
        await using (var population = new NpgsqlCommand(thirtyDayPopulation + ",\n" + periodSql[5..], postgres, transaction))
        await using (var result = await population.ExecuteReaderAsync())
        {
            var seen = false;
            while (await result.ReadAsync())
            {
                if (result.GetFieldValue<DateOnly>(0) == new DateOnly(2026, 9, 1) &&
                    result.GetFieldValue<DateOnly>(1) == new DateOnly(2026, 9, 30))
                {
                    seen = result.GetDecimal(3) == 50m;
                }
            }
            if (!seen)
            {
                throw new InvalidDataException("Thirty-day population calculation missing or incorrect.");
            }
        }
        Console.WriteLine("PASS Thirty-day population calculation includes the entire selected range.");

        var mtdTranslation = BaselineKpiSql.Definitions["K_ENT_CONTRACT_MTD"];
        var mtdDefinition = revenueDefinition with
        {
            KpiId = "K_ENT_CONTRACT_MTD", ReferenceSql = mtdTranslation.ReferenceSql,
            PostgreSql = mtdTranslation.PostgreSql, Dependencies = mtdTranslation.Dependencies,
            Window = mtdTranslation.Window
        };
        // Month boundaries are intentionally not Gregorian.
        var monthStart = new DateOnly(2026, 9, 23);
        var calendar = Enumerable.Range(0, 31).ToDictionary(i => monthStart.AddDays(i), i => i + 1);
        var cumulative = Enumerable.Range(0, 31).Select(i =>
            new KpiPoint(monthStart.AddDays(i), null, i + 1m)).ToArray();
        var mtd = PeriodPopulationSql.MonthToDateValues(mtdDefinition, calendar, cumulative);
        if (mtd.Count != 30 || mtd[^1].From != monthStart || mtd[^1].Through != monthStart.AddDays(30) ||
            mtd[^1].Value != 31m || mtd.Any(value => value.From != monthStart) ||
            PeriodPopulationSql.MonthToDateValues(mtdDefinition, calendar, cumulative.Skip(1).ToArray()).Count != 0 ||
            PeriodPopulationSql.MonthToDateValues(mtdDefinition with { PostgreSql = "SELECT 1" }, calendar, cumulative).Count != 0)
        {
            throw new InvalidDataException("MTD must use the complete pinned calendar window and exact registered query.");
        }
        Console.WriteLine("PASS Calendar-aligned MTD uses the cumulative endpoint, including a 31-day month.");




        await CheckAsync(postgres, transaction, "K_WF1_SLA", """
            CREATE TABLE order_fact(created_at TEXT, paid_at TEXT, picked_at TEXT,
                handed_over_at TEXT, delivered_at TEXT, promised_by TEXT);
            INSERT INTO order_fact VALUES
                ('2026-09-24 17:00:00','2026-09-24 18:00:00','2026-09-24 19:00:00',
                 '2026-09-24 20:00:00','2026-09-24 20:00:00','2026-09-24 20:00:00'),
                ('2026-09-25 17:06:00','2026-09-25 18:06:00','2026-09-25 19:06:00',
                 '2026-09-25 20:06:00','2026-09-25 20:06:00','2026-09-25 20:06:00');
            """, """
            WITH order_fact(created_at, paid_at, picked_at, handed_over_at, delivered_at, promised_by) AS (
                VALUES (timestamp '2026-09-24 17:00:00', timestamp '2026-09-24 18:00:00',
                    timestamp '2026-09-24 19:00:00', timestamp '2026-09-24 20:00:00',
                    timestamp '2026-09-24 20:00:00', timestamp '2026-09-24 20:00:00'),
                    (timestamp '2026-09-25 17:06:00', timestamp '2026-09-25 18:06:00',
                    timestamp '2026-09-25 19:06:00', timestamp '2026-09-25 20:06:00',
                    timestamp '2026-09-25 20:06:00', timestamp '2026-09-25 20:06:00')
            )
            """, [(new(2026, 9, 24), 100m), (new(2026, 9, 25), 0m)]);

        await CheckAsync(postgres, transaction, "K_SAL_CONV", """
            CREATE TABLE web_sessions(date TEXT, sessions INTEGER);
            CREATE TABLE orders(created_at TEXT);
            INSERT INTO web_sessions VALUES ('2026-09-24',0), ('2026-09-25',2);
            INSERT INTO orders VALUES ('2026-09-24 17:00:00'), ('2026-09-25 17:00:00');
            """, """
            WITH web_sessions(date, sessions) AS (VALUES (date '2026-09-24',0), (date '2026-09-25',2)),
                orders(created_at) AS (VALUES (timestamp '2026-09-24 17:00:00'), (timestamp '2026-09-25 17:00:00'))
            """, [(new(2026, 9, 24), null), (new(2026, 9, 25), 50m)]);
    }

    private static async Task CheckAsync(NpgsqlConnection postgres, NpgsqlTransaction transaction, string kpiId,
        string sqliteSetup, string postgresSetup, (DateOnly Day, decimal? Value)[] expected)
    {
        var translation = BaselineKpiSql.Definitions[kpiId];
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        await using var oracle = sqlite.CreateCommand();
        oracle.CommandText = sqliteSetup;
        await oracle.ExecuteNonQueryAsync();
        oracle.CommandText = translation.ReferenceSql;
        await using var product = new NpgsqlCommand(postgresSetup + "\n" + translation.PostgreSql, postgres, transaction);
        if (!(await ReadAsync(oracle)).SequenceEqual(expected) || !(await ReadAsync(product)).SequenceEqual(expected))
        {
            throw new InvalidDataException($"{kpiId} boundary fixture differed from its expected outcome.");
        }

        Console.WriteLine($"PASS {kpiId} PostgreSQL/SQLite boundary cases: {expected.Length}");
    }

    private static async Task<(DateOnly Day, decimal? Value)[]> ReadAsync(DbCommand command)
    {
        await using var reader = await command.ExecuteReaderAsync();
        var results = new List<(DateOnly Day, decimal? Value)>();
        while (await reader.ReadAsync())
        {
            var date = command is NpgsqlCommand
                ? reader.GetFieldValue<DateOnly>(0)
                : DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            results.Add((date, reader.IsDBNull(1) ? null : Convert.ToDecimal(reader.GetValue(1), CultureInfo.InvariantCulture)));
        }
        return results.OrderBy(row => row.Day).ToArray();
    }

    private static string Format(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private sealed record TicketRow(
        [property: JsonPropertyName("created_at")] string CreatedAt,
        [property: JsonPropertyName("first_response_at")] string? FirstResponseAt,
        [property: JsonPropertyName("team_id")] string TeamId);
}
