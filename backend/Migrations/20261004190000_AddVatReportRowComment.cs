using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <summary>
    /// Optional note on Poland VAT report rows (manual orders without product lines).
    /// </summary>
    [Migration( "20261004190000_AddVatReportRowComment" )]
    public class AddVatReportRowComment : Migration
    {
        protected override void Up( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "VatReportRows"
                    ADD COLUMN IF NOT EXISTS "Comment" character varying(1024) NULL;
                """ );
        }

        protected override void Down( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "VatReportRows"
                    DROP COLUMN IF EXISTS "Comment";
                """ );
        }
    }
}
