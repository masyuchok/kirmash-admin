using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <summary>
    /// Allow recreating Wydanie sync rows after cancel (edit books in manual orders).
    /// Uniqueness applies only to active (non-cancelled) rows.
    /// </summary>
    [Migration( "20261003190000_FilterShopifyDeliverySyncUniqueIndex" )]
    public class FilterShopifyDeliverySyncUniqueIndex : Migration
    {
        protected override void Up( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_Order_Product_Offer";
                DROP INDEX IF EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_ShopifyOrderId_ShopifyProductId_ShopifyVariantId_OfferId";

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_Order_Product_Offer_Active"
                    ON "KirmaBukinistkaShopifyDeliverySyncs" ("ShopifyOrderId", "ShopifyProductId", "ShopifyVariantId", "OfferId")
                    WHERE "IsCancelled" = FALSE;
                """ );
        }

        protected override void Down( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_Order_Product_Offer_Active";

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_Order_Product_Offer"
                    ON "KirmaBukinistkaShopifyDeliverySyncs" ("ShopifyOrderId", "ShopifyProductId", "ShopifyVariantId", "OfferId");
                """ );
        }
    }
}
