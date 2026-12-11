using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <summary>
    /// Payments can optionally be excluded from VAT-report profit expense outflows
    /// (e.g. internal account transfers recorded as аплата).
    /// </summary>
    [Migration( "20261005193000_AddFinanceMovementIncludeInExpenses" )]
    public class AddFinanceMovementIncludeInExpenses : Migration
    {
        protected override void Up( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "FinanceMovements"
                    ADD COLUMN IF NOT EXISTS "IncludeInExpenses" boolean NOT NULL DEFAULT true;
                """ );
        }

        protected override void Down( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "FinanceMovements"
                    DROP COLUMN IF EXISTS "IncludeInExpenses";
                """ );
        }
    }
}
