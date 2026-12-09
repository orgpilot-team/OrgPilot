using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209130000_ScopedPeriodPopulation")]
public sealed class ScopedPeriodPopulation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "period_population",
            schema: "kpi",
            columns: table => new
            {
                query_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                result_hash = table.Column<string>(type: "text", nullable: false),
                values_json = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("period_population_pkey", row => row.query_id);
                table.ForeignKey(
                    name: "period_population_query_id_fkey",
                    column: row => row.query_id,
                    principalSchema: "kpi",
                    principalTable: "query_runs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.Sql("""
        REVOKE ALL ON kpi.period_population FROM PUBLIC;
        CREATE FUNCTION kpi.record_period_population(p_query text,p_hash text,p_values jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_values) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND q."Sql"=d."PostgreSql"
                    AND q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT','K_ORG_FRT_MED','K_WF1_SLA','K_WF2_SLA','K_SAL_PAYFAIL','K_SAL_PAYFAIL_BY_CH','K_ENT_FC_SLA','K_DIG_SPEND','K_OPS_ONTIME','K_OPS_PICK_MED','K_WH_PICK_MED','K_WH_PICK_12H_PCT','K_WH_INSPECT_MED','K_SHP_HANDOVER_MED','K_SHP_ONTIME','K_SHP_ONTIME_BY_CITY','K_SHP_DELIV_DAYS_MED','K_SUP_FRT_MED','K_SUP_CSAT','K_RSP_FRT_MED','K_RSP_CSAT','K_CMP_RES_48H_PCT','K_CMP_RES_MED','K_RSP_FRT_2H_PCT','K_SAL_CONV','K_WH_DAMAGE_RATE')
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_values)=0 OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                GROUP BY a."From",a."Through",a."Dimension"
                HAVING count(*)<>1 OR a."From" IS NULL OR a."Through" IS NULL
                    OR a."Through"-a."From" NOT BETWEEN 1 AND 19 OR count(a."Value")<>1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                WHERE (SELECT count(DISTINCT p."Date") FROM kpi.query_points p
                    WHERE p."QueryId"=p_query AND p."Dimension" IS NOT DISTINCT FROM a."Dimension"
                    AND p."Date" BETWEEN a."From" AND a."Through" AND p."Status"='available'
                    AND p."Value" IS NOT NULL)<>a."Through"-a."From"+1
            ) THEN RETURN false; END IF;
            INSERT INTO kpi.period_population(query_id,result_hash,values_json)
                VALUES(p_query,p_hash,p_values) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.period_population r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.values_json=p_values);
        END
        $body$;
        CREATE FUNCTION kpi.read_scoped_period_population(p_snapshot text,p_scope text,p_measure text,
            p_query text,p_from date,p_to date,p_dimension_type text,p_dimension_value text)
        RETURNS numeric LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT a."Value"
            FROM kpi.period_population r
            JOIN kpi.query_runs q ON q."Id"=r.query_id AND q."ResultHash"=r.result_hash
            CROSS JOIN LATERAL jsonb_to_recordset(r.values_json) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
            WHERE r.query_id=p_query AND q."SnapshotId"=p_snapshot AND q."KpiId"=p_measure
                AND p_to-p_from BETWEEN 1 AND 19
                AND a."From"=p_from AND a."Through"=p_to AND a."Dimension" IS NOT DISTINCT FROM p_dimension_value
                AND (p_dimension_type IS NULL)=(p_dimension_value IS NULL)
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                AND (SELECT count(DISTINCT h.period)
                    FROM kpi.read_scoped_verified_metric_history(p_snapshot,p_scope,ARRAY[p_measure],
                        p_from,p_to,p_dimension_type,p_dimension_value,21) h
                    WHERE h.query_id=p_query)=p_to-p_from+1
        $body$;
        REVOKE ALL ON FUNCTION kpi.record_period_population(text,text,jsonb),
            kpi.read_scoped_period_population(text,text,text,text,date,date,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.record_period_population(text,text,jsonb) TO orgpilot_worker;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_period_population(text,text,text,text,date,date,text,text) TO orgpilot_api;
        """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        DROP FUNCTION kpi.read_scoped_period_population(text,text,text,text,date,date,text,text);
        DROP FUNCTION kpi.record_period_population(text,text,jsonb);
        """);
        migrationBuilder.DropTable(name: "period_population", schema: "kpi");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        ScopedExactPeriodRevenue.BuildModel(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredPeriodPopulationRow", entity =>
        {
            entity.ToTable("period_population", "kpi");
            entity.Property<string>("QueryId").HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("Values").HasColumnName("values_json").HasColumnType("jsonb").IsRequired();
            entity.HasKey("QueryId").HasName("period_population_pkey");
            entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null).WithOne()
                .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.Models.StoredPeriodPopulationRow", "QueryId")
                .OnDelete(DeleteBehavior.NoAction).IsRequired().HasConstraintName("period_population_query_id_fkey");
        });
    }
}
