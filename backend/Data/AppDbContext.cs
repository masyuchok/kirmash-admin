using Microsoft.EntityFrameworkCore;
using backend.Models;

namespace backend.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext( DbContextOptions<AppDbContext> options )
        : base( options ) { }

        public DbSet<Product> Products { get; set; } = default!;
        public DbSet<ProductVatRate> ProductVatRates { get; set; } = default!;
        public DbSet<Supplier> Suppliers { get; set; } = default!;
        public DbSet<Supply> Supplies { get; set; } = default!;
        public DbSet<SupplyProduct> SupplyProducts { get; set; } = default!;
        public DbSet<VatReport> VatReports { get; set; } = default!;
        public DbSet<VatReportRow> VatReportRows { get; set; } = default!;
        public DbSet<VatReportRowItem> VatReportRowItems { get; set; } = default!;
        public DbSet<VatReportExpense> VatReportExpenses { get; set; } = default!;
        public DbSet<VatReportExpenseProduct> VatReportExpenseProducts { get; set; } = default!;
        public DbSet<VatReportCashSale> VatReportCashSales { get; set; } = default!;
        public DbSet<VatReportUnpaidAllocation> VatReportUnpaidAllocations { get; set; } = default!;
        public DbSet<InvoiceSettings> InvoiceSettings { get; set; } = default!;
        public DbSet<ExpenseInvoiceType> ExpenseInvoiceTypes { get; set; } = default!;
        public DbSet<InventoryProductSale> InventoryProductSales { get; set; } = default!;
        public DbSet<InventorySalesSyncState> InventorySalesSyncStates { get; set; } = default!;
        public DbSet<SupplierInventoryPriceOverride> SupplierInventoryPriceOverrides { get; set; } = default!;
        public DbSet<KirmaBukinistkaOffer> KirmaBukinistkaOffers { get; set; } = default!;
        public DbSet<KirmaBukinistkaPendingOfferSaleDeduction> KirmaBukinistkaPendingOfferSaleDeductions { get; set; } = default!;
        public DbSet<KirmaBukinistkaReceiptDraft> KirmaBukinistkaReceiptDrafts { get; set; } = default!;
        public DbSet<KirmaBukinistkaReceiptDraftLine> KirmaBukinistkaReceiptDraftLines { get; set; } = default!;
        public DbSet<KirmaBukinistkaPosSale> KirmaBukinistkaPosSales { get; set; } = default!;
        public DbSet<KirmaBukinistkaPosSyncState> KirmaBukinistkaPosSyncStates { get; set; } = default!;
        public DbSet<KirmaBukinistkaOdooOwnStockBuffer> KirmaBukinistkaOdooOwnStockBuffers { get; set; } = default!;
        public DbSet<KirmaBukinistkaShopifyDeliverySync> KirmaBukinistkaShopifyDeliverySyncs { get; set; } = default!;
        public DbSet<KirmaBukinistkaShopifyDeliverySyncState> KirmaBukinistkaShopifyDeliverySyncStates { get; set; } = default!;
        public DbSet<FinancePerson> FinancePersons { get; set; } = default!;
        public DbSet<FinanceMovement> FinanceMovements { get; set; } = default!;
        public DbSet<FinanceRecurringExpense> FinanceRecurringExpenses { get; set; } = default!;
        public DbSet<FinanceRecurringApplication> FinanceRecurringApplications { get; set; } = default!;
        public DbSet<VatAutoFinanceSettings> VatAutoFinanceSettings { get; set; } = default!;
        public DbSet<VatPeriodFinancePayment> VatPeriodFinancePayments { get; set; } = default!;
        public DbSet<Kirmash> Kirmashes { get; set; } = default!;
        public DbSet<KirmashLine> KirmashLines { get; set; } = default!;
        public DbSet<KirmashPriceTag> KirmashPriceTags { get; set; } = default!;
        public DbSet<ConsignmentSeller> ConsignmentSellers { get; set; } = default!;
        public DbSet<ConsignmentTransfer> ConsignmentTransfers { get; set; } = default!;
        public DbSet<ConsignmentTransferLine> ConsignmentTransferLines { get; set; } = default!;
        public DbSet<ConsignmentInvoice> ConsignmentInvoices { get; set; } = default!;
        public DbSet<ConsignmentInvoiceLine> ConsignmentInvoiceLines { get; set; } = default!;

        protected override void OnModelCreating( ModelBuilder modelBuilder )
        {
            base.OnModelCreating( modelBuilder );

            modelBuilder.Entity<ProductVatRate>( entity =>
            {
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.VatRatePercent )
                    .HasPrecision( 5, 2 )
                    .HasDefaultValue( 23m );
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => x.ShopifyProductId )
                    .IsUnique();
            } );

            modelBuilder.Entity<SupplyProduct>( entity =>
            {
                entity.HasOne( sp => sp.Supply )
                    .WithMany( s => s.SupplyProducts )
                    .HasForeignKey( sp => sp.SupplyId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( sp => sp.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( sp => sp.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 )
                    .HasDefaultValue( string.Empty );
                entity.Property( sp => sp.ProductTitle )
                    .IsRequired()
                    .HasMaxLength( 512 )
                    .HasDefaultValue( string.Empty );
                entity.Property( sp => sp.ProductAuthor )
                    .IsRequired()
                    .HasMaxLength( 256 )
                    .HasDefaultValue( string.Empty );
                entity.Property( sp => sp.Quantity )
                    .IsRequired();
                entity.Property( sp => sp.SupplierPrice )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( sp => sp.VatRatePercent )
                    .HasColumnType( "numeric(7,2)" )
                    .HasDefaultValue( 23m );
                entity.Property( sp => sp.MarginPercent )
                    .HasColumnType( "numeric(7,2)" );
                entity.Property( sp => sp.SalePrice )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( sp => sp.SyncWithShopify )
                    .HasDefaultValue( true );
                entity.Property( sp => sp.IsReturnFinalized )
                    .HasDefaultValue( false );

                entity.HasIndex( sp => new { sp.SupplyId, sp.ShopifyProductId, sp.ShopifyVariantId } )
                    .IsUnique();
            } );

            modelBuilder.Entity<VatReport>( entity =>
            {
                entity.Property( r => r.PeriodYear )
                    .IsRequired();
                entity.Property( r => r.PeriodMonth )
                    .IsRequired();
                entity.Property( r => r.Type )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( r => r.Name )
                    .IsRequired()
                    .HasMaxLength( 256 );
                entity.Property( r => r.Document )
                    .HasMaxLength( 1024 );
                entity.Property( r => r.Vat )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.VatCredit )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.VatToPay )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.Documents )
                    .HasColumnType( "text[]" );
                entity.Property( r => r.ShopifyOrderIds )
                    .HasColumnType( "text[]" );
                entity.Property( r => r.CreatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<VatReportExpense>( entity =>
            {
                entity.HasOne( x => x.VatReport )
                    .WithMany( r => r.Expenses )
                    .HasForeignKey( x => x.VatReportId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.HasOne( x => x.ExpenseInvoiceType )
                    .WithMany( t => t.Expenses )
                    .HasForeignKey( x => x.ExpenseInvoiceTypeId )
                    .OnDelete( DeleteBehavior.Restrict );

                entity.Property( x => x.GrossAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.VatAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.NetAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.ExpenseDateUtc )
                    .IsRequired();
                entity.Property( x => x.Comment )
                    .HasMaxLength( 1024 );
                entity.Property( x => x.InvoiceNumber )
                    .HasMaxLength( 128 );
                entity.Property( x => x.InvoiceFileName )
                    .HasMaxLength( 512 );
                entity.Property( x => x.InvoiceContentType )
                    .HasMaxLength( 128 );
                entity.Property( x => x.InvoiceData )
                    .HasColumnType( "bytea" );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();

                entity.HasOne( x => x.Supplier )
                    .WithMany()
                    .HasForeignKey( x => x.SupplierId )
                    .OnDelete( DeleteBehavior.SetNull );
            } );

            modelBuilder.Entity<VatReportExpenseProduct>( entity =>
            {
                entity.HasOne( x => x.VatReportExpense )
                    .WithMany( e => e.Products )
                    .HasForeignKey( x => x.VatReportExpenseId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 )
                    .HasDefaultValue( string.Empty );
                entity.Property( x => x.ProductTitle )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.Quantity )
                    .IsRequired();
                entity.Property( x => x.UnitGrossPrice )
                    .HasColumnType( "numeric(12,2)" )
                    .HasDefaultValue( 0m );
            } );

            modelBuilder.Entity<VatReportCashSale>( entity =>
            {
                entity.HasOne( x => x.VatReport )
                    .WithMany( r => r.CashSales )
                    .HasForeignKey( x => x.VatReportId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 )
                    .HasDefaultValue( string.Empty );
                entity.Property( x => x.ProductTitle )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.Quantity )
                    .IsRequired();
                entity.Property( x => x.UnitPrice )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.GrossAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<VatReportUnpaidAllocation>( entity =>
            {
                entity.HasOne( x => x.VatReportExpense )
                    .WithMany()
                    .HasForeignKey( x => x.VatReportExpenseId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ProductTitle )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();

                entity.HasIndex( x => new
                {
                    x.SalePeriodYear,
                    x.SalePeriodMonth,
                    x.ShopifyProductId,
                    x.ShopifyVariantId,
                    x.SupplierId
                } ).IsUnique();
            } );

            modelBuilder.Entity<VatReportRow>( entity =>
            {
                entity.HasOne( r => r.VatReport )
                    .WithMany( r => r.Rows )
                    .HasForeignKey( r => r.VatReportId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( r => r.ShopifyOrderId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( r => r.OrderNumber )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( r => r.OrderDateUtc )
                    .IsRequired();
                entity.Property( r => r.VatRatePercent )
                    .HasColumnType( "numeric(5,2)" );
                entity.Property( r => r.GrossAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.VatAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.NetAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.ShippingGrossAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.ShippingNetAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( r => r.InvoiceFileName )
                    .HasMaxLength( 512 );
                entity.Property( r => r.InvoiceContentType )
                    .HasMaxLength( 128 );
                entity.Property( r => r.InvoiceData )
                    .HasColumnType( "bytea" );
                entity.Property( r => r.Comment )
                    .HasMaxLength( 1024 );
            } );

            modelBuilder.Entity<VatReportRowItem>( entity =>
            {
                entity.HasOne( i => i.VatReportRow )
                    .WithMany( r => r.Items )
                    .HasForeignKey( i => i.VatReportRowId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( i => i.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( i => i.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( i => i.VariantTitle )
                    .IsRequired()
                    .HasMaxLength( 256 );
                entity.Property( i => i.ProductTitle )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( i => i.Barcode )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( i => i.ProductType )
                    .HasMaxLength( 256 );
                entity.Property( i => i.Quantity )
                    .IsRequired();
                entity.Property( i => i.UnitPrice )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( i => i.GrossAmount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( i => i.AssignedVatRatePercent )
                    .HasColumnType( "numeric(5,2)" );
                entity.Property( i => i.AssignmentReason )
                    .IsRequired()
                    .HasMaxLength( 256 );
            } );

            modelBuilder.Entity<InvoiceSettings>( entity =>
            {
                entity.Property( x => x.CompanyName )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.Address )
                    .IsRequired()
                    .HasMaxLength( 1024 );
                entity.Property( x => x.Email )
                    .IsRequired()
                    .HasMaxLength( 320 );
                entity.Property( x => x.Website )
                    .IsRequired()
                    .HasMaxLength( 1024 );
                entity.Property( x => x.Nip )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.Currency )
                    .IsRequired()
                    .HasMaxLength( 16 );
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<ExpenseInvoiceType>( entity =>
            {
                entity.Property( x => x.Name )
                    .IsRequired()
                    .HasMaxLength( 256 );
                entity.Property( x => x.IsSystem )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<InventoryProductSale>( entity =>
            {
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.PeriodYear )
                    .IsRequired();
                entity.Property( x => x.PeriodMonth )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => new { x.PeriodYear, x.PeriodMonth, x.ShopifyProductId, x.ShopifyVariantId } )
                    .IsUnique();
            } );

            modelBuilder.Entity<InventorySalesSyncState>( entity =>
            {
                entity.Property( x => x.FullSyncCompleted )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<SupplierInventoryPriceOverride>( entity =>
            {
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.NetUnitPrice )
                    .HasPrecision( 18, 2 );
                entity.Property( x => x.VatRatePercent )
                    .HasPrecision( 5, 2 );
                entity.Property( x => x.MarginPercent )
                    .HasPrecision( 5, 2 );
                entity.Property( x => x.SalePrice )
                    .HasPrecision( 18, 2 );
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => new { x.SupplierId, x.ShopifyProductId, x.ShopifyVariantId } )
                    .IsUnique();
                entity.HasOne( x => x.Supplier )
                    .WithMany()
                    .HasForeignKey( x => x.SupplierId )
                    .OnDelete( DeleteBehavior.Cascade );
            } );

            modelBuilder.Entity<KirmaBukinistkaOffer>( entity =>
            {
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ProductName )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.ProductAuthor )
                    .HasMaxLength( 256 );
                entity.Property( x => x.MainImageUrl )
                    .HasMaxLength( 2048 );
                entity.Property( x => x.ProductAdminUrl )
                    .IsRequired()
                    .HasMaxLength( 2048 );
                entity.Property( x => x.StorefrontUrl )
                    .HasMaxLength( 2048 );
                entity.Property( x => x.SupplierName )
                    .HasMaxLength( 256 );
                entity.Property( x => x.GrossUnitCost )
                    .HasPrecision( 18, 2 );
                entity.Property( x => x.Status )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( x => x.Direction )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( x => x.AcceptedListPrice )
                    .HasPrecision( 18, 2 );
                entity.Property( x => x.SyncOnSale )
                    .IsRequired();
                entity.Property( x => x.IsAssignment )
                    .IsRequired();
                entity.Property( x => x.PeerPriceChangePending )
                    .IsRequired();
                entity.Property( x => x.CreatedByLogin )
                    .IsRequired()
                    .HasMaxLength( 256 );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => x.CreatedAtUtc );
                entity.HasIndex( x => new { x.Direction, x.Status, x.ShopifyProductId } );
                entity.HasIndex( x => new { x.Direction, x.Status, x.OdooProductId } );
                entity.HasIndex( x => x.PeerPriceChangePending );
            } );

            modelBuilder.Entity<KirmaBukinistkaPendingOfferSaleDeduction>( entity =>
            {
                entity.Property( x => x.Source )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( x => x.SourceKey )
                    .IsRequired()
                    .HasMaxLength( 128 );
                entity.Property( x => x.Quantity )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => new { x.Source, x.SourceKey, x.OfferId } )
                    .IsUnique();
                entity.HasOne( x => x.Offer )
                    .WithMany()
                    .HasForeignKey( x => x.OfferId )
                    .OnDelete( DeleteBehavior.Cascade );
            } );

            modelBuilder.Entity<KirmaBukinistkaReceiptDraft>( entity =>
            {
                entity.Property( x => x.Status )
                    .IsRequired()
                    .HasMaxLength( 32 );
                entity.Property( x => x.CreatedByLogin )
                    .IsRequired()
                    .HasMaxLength( 256 );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
                entity.Property( x => x.LastError )
                    .HasMaxLength( 2048 );
                entity.Property( x => x.OdooPickingName )
                    .HasMaxLength( 128 );
                entity.HasIndex( x => x.Status );
                entity.HasMany( x => x.Lines )
                    .WithOne( x => x.ReceiptDraft )
                    .HasForeignKey( x => x.ReceiptDraftId )
                    .OnDelete( DeleteBehavior.Cascade );
            } );

            modelBuilder.Entity<KirmaBukinistkaReceiptDraftLine>( entity =>
            {
                entity.Property( x => x.OdooProductName )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.ListPrice )
                    .HasPrecision( 18, 2 );
                entity.HasIndex( x => new { x.ReceiptDraftId, x.OfferId } )
                    .IsUnique();
            } );

            modelBuilder.Entity<KirmaBukinistkaPosSale>( entity =>
            {
                entity.Property( x => x.OdooPosOrderName )
                    .HasMaxLength( 128 );
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ProductName )
                    .IsRequired()
                    .HasMaxLength( 512 );
                entity.Property( x => x.SoldAtUtc )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.Property( x => x.IsOwnStock )
                    .IsRequired();
                entity.Property( x => x.IsReversed )
                    .IsRequired();
                entity.Property( x => x.IsReturn )
                    .IsRequired();
                entity.Property( x => x.IsInvoiced )
                    .IsRequired();
                entity.HasIndex( x => x.SoldAtUtc );
                entity.HasIndex( x => x.OdooProductId );
                entity.HasIndex( x => x.IsInvoiced );
            } );

            modelBuilder.Entity<KirmaBukinistkaPosSyncState>( entity =>
            {
                entity.Property( x => x.LastSyncedAtUtc );
                entity.Property( x => x.LastProcessedOrderId );
            } );

            modelBuilder.Entity<KirmaBukinistkaOdooOwnStockBuffer>( entity =>
            {
                entity.Property( x => x.OdooProductId )
                    .IsRequired();
                entity.Property( x => x.OwnQtyRemaining )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => x.OdooProductId )
                    .IsUnique();
            } );

            modelBuilder.Entity<KirmaBukinistkaShopifyDeliverySync>( entity =>
            {
                entity.Property( x => x.ShopifyOrderId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyOrderNumber )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyProductId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId )
                    .IsRequired()
                    .HasMaxLength( 64 );
                entity.Property( x => x.OdooPickingName )
                    .HasMaxLength( 128 );
                entity.Property( x => x.IsCancelled )
                    .IsRequired();
                entity.Property( x => x.CancelledAtUtc );
                entity.Property( x => x.SoldAtUtc )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => new
                    {
                        x.ShopifyOrderId,
                        x.ShopifyProductId,
                        x.ShopifyVariantId,
                        x.OfferId
                    } )
                    .IsUnique()
                    .HasFilter( "\"IsCancelled\" = FALSE" );
                entity.HasIndex( x => x.SoldAtUtc );
            } );

            modelBuilder.Entity<KirmaBukinistkaShopifyDeliverySyncState>( entity =>
            {
                entity.Property( x => x.LastSyncedAtUtc );
            } );

            modelBuilder.Entity<FinancePerson>( entity =>
            {
                entity.Property( x => x.Name )
                    .IsRequired()
                    .HasMaxLength( 128 );
                entity.Property( x => x.SortOrder )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.HasIndex( x => x.Name )
                    .IsUnique();
            } );

            modelBuilder.Entity<FinanceMovement>( entity =>
            {
                entity.HasOne( x => x.Person )
                    .WithMany( p => p.Movements )
                    .HasForeignKey( x => x.PersonId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.HasOne( x => x.RecurringExpense )
                    .WithMany( r => r.GeneratedMovements )
                    .HasForeignKey( x => x.RecurringExpenseId )
                    .OnDelete( DeleteBehavior.SetNull );

                entity.Property( x => x.Kind )
                    .IsRequired();
                entity.Property( x => x.Amount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.Description )
                    .IsRequired()
                    .HasMaxLength( 1024 );
                entity.Property( x => x.MovementDate )
                    .IsRequired();
                entity.Property( x => x.IncludeInExpenses )
                    .IsRequired()
                    .HasDefaultValue( true );
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<FinanceRecurringExpense>( entity =>
            {
                entity.HasOne( x => x.Person )
                    .WithMany( p => p.RecurringExpenses )
                    .HasForeignKey( x => x.PersonId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( x => x.Kind )
                    .IsRequired();
                entity.Property( x => x.Amount )
                    .HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.Description )
                    .IsRequired()
                    .HasMaxLength( 1024 );
                entity.Property( x => x.DayOfMonth )
                    .IsRequired();
                entity.Property( x => x.StartDate )
                    .IsRequired();
                entity.Property( x => x.EndDate );
                entity.Property( x => x.IsActive )
                    .IsRequired();
                entity.Property( x => x.CreatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<FinanceRecurringApplication>( entity =>
            {
                entity.HasOne( x => x.RecurringExpense )
                    .WithMany( r => r.Applications )
                    .HasForeignKey( x => x.RecurringExpenseId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.HasOne( x => x.Movement )
                    .WithMany()
                    .HasForeignKey( x => x.MovementId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.Property( x => x.AppliedAtUtc )
                    .IsRequired();

                entity.HasIndex( x => new { x.RecurringExpenseId, x.Year, x.Month } )
                    .IsUnique();
            } );

            modelBuilder.Entity<VatAutoFinanceSettings>( entity =>
            {
                entity.HasKey( x => x.Id );
                entity.Property( x => x.IsEnabled )
                    .IsRequired();
                entity.Property( x => x.UpdatedAtUtc )
                    .IsRequired();
            } );

            modelBuilder.Entity<VatPeriodFinancePayment>( entity =>
            {
                entity.HasOne( x => x.FinanceMovement )
                    .WithMany()
                    .HasForeignKey( x => x.FinanceMovementId )
                    .OnDelete( DeleteBehavior.Cascade );

                entity.HasIndex( x => new { x.PeriodYear, x.PeriodMonth } )
                    .IsUnique();
            } );

            modelBuilder.Entity<Kirmash>( entity =>
            {
                entity.ToTable( "Kirmashes" );
                entity.Property( x => x.Title ).IsRequired().HasMaxLength( 256 );
                entity.Property( x => x.Description ).IsRequired();
                entity.Property( x => x.Status ).IsRequired().HasMaxLength( 32 );
                entity.Property( x => x.CreatedAtUtc ).IsRequired();
                entity.Property( x => x.UpdatedAtUtc ).IsRequired();
            } );

            modelBuilder.Entity<KirmashLine>( entity =>
            {
                entity.ToTable( "KirmashLines" );
                entity.HasOne( x => x.Kirmash )
                    .WithMany( x => x.Lines )
                    .HasForeignKey( x => x.KirmashId )
                    .OnDelete( DeleteBehavior.Cascade );
                entity.Property( x => x.ShopifyProductId ).IsRequired().HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId ).IsRequired().HasMaxLength( 64 );
                entity.Property( x => x.Title ).IsRequired().HasMaxLength( 512 );
                entity.Property( x => x.UnitPrice ).HasColumnType( "numeric(12,2)" );
                entity.HasIndex( x => x.KirmashId );
            } );

            modelBuilder.Entity<KirmashPriceTag>( entity =>
            {
                entity.ToTable( "KirmashPriceTags" );
                entity.HasOne( x => x.Kirmash )
                    .WithMany( x => x.PriceTags )
                    .HasForeignKey( x => x.KirmashId )
                    .OnDelete( DeleteBehavior.Cascade );
                entity.HasOne( x => x.KirmashLine )
                    .WithMany( x => x.PriceTags )
                    .HasForeignKey( x => x.KirmashLineId )
                    .OnDelete( DeleteBehavior.Cascade );
                entity.Property( x => x.Title ).IsRequired().HasMaxLength( 512 );
                entity.Property( x => x.UnitPrice ).HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.CheckoutUrl ).IsRequired().HasMaxLength( 2048 );
                entity.HasIndex( x => x.KirmashId );
                entity.HasIndex( x => x.KirmashLineId );
            } );

            modelBuilder.Entity<ConsignmentSeller>( entity =>
            {
                entity.ToTable( "ConsignmentSellers" );
                entity.Property( x => x.CompanyName ).IsRequired().HasMaxLength( 256 );
                entity.Property( x => x.Nip ).IsRequired().HasMaxLength( 64 );
                entity.Property( x => x.CountryCode ).IsRequired().HasMaxLength( 8 );
                entity.Property( x => x.Address ).IsRequired().HasMaxLength( 512 );
                entity.Property( x => x.City ).IsRequired().HasMaxLength( 128 );
                entity.Property( x => x.PostalCode ).IsRequired().HasMaxLength( 32 );
                entity.Property( x => x.Email ).HasMaxLength( 256 );
                entity.Property( x => x.Phone ).HasMaxLength( 64 );
                entity.Property( x => x.CreatedAtUtc ).IsRequired();
                entity.Property( x => x.UpdatedAtUtc ).IsRequired();
                entity.HasIndex( x => x.CompanyName );
            } );

            modelBuilder.Entity<ConsignmentTransfer>( entity =>
            {
                entity.ToTable( "ConsignmentTransfers" );
                entity.HasOne( x => x.Seller )
                    .WithMany( x => x.Transfers )
                    .HasForeignKey( x => x.SellerId )
                    .OnDelete( DeleteBehavior.Restrict );
                entity.Property( x => x.Note ).HasMaxLength( 2000 );
                entity.Property( x => x.TransferredAtUtc ).IsRequired();
                entity.Property( x => x.CreatedAtUtc ).IsRequired();
                entity.HasIndex( x => x.SellerId );
                entity.HasIndex( x => x.TransferredAtUtc );
            } );

            modelBuilder.Entity<ConsignmentTransferLine>( entity =>
            {
                entity.ToTable( "ConsignmentTransferLines" );
                entity.HasOne( x => x.Transfer )
                    .WithMany( x => x.Lines )
                    .HasForeignKey( x => x.TransferId )
                    .OnDelete( DeleteBehavior.Cascade );
                entity.Property( x => x.ShopifyProductId ).IsRequired().HasMaxLength( 64 );
                entity.Property( x => x.ShopifyVariantId ).IsRequired().HasMaxLength( 64 ).HasDefaultValue( string.Empty );
                entity.Property( x => x.ProductName ).IsRequired().HasMaxLength( 512 );
                entity.Property( x => x.UnitPrice ).HasColumnType( "numeric(12,2)" );
                entity.HasIndex( x => x.TransferId );
                entity.HasIndex( x => x.ShopifyProductId );
            } );

            modelBuilder.Entity<ConsignmentInvoice>( entity =>
            {
                entity.ToTable( "ConsignmentInvoices" );
                entity.HasOne( x => x.Seller )
                    .WithMany( x => x.Invoices )
                    .HasForeignKey( x => x.SellerId )
                    .OnDelete( DeleteBehavior.Restrict );
                entity.Property( x => x.InvoiceNumber ).IsRequired().HasMaxLength( 128 );
                entity.Property( x => x.ShopifyOrderId ).HasMaxLength( 128 );
                entity.Property( x => x.InvoiceDateUtc ).IsRequired();
                entity.Property( x => x.CreatedAtUtc ).IsRequired();
                entity.HasIndex( x => x.SellerId );
                entity.HasIndex( x => x.VatReportId );
            } );

            modelBuilder.Entity<ConsignmentInvoiceLine>( entity =>
            {
                entity.ToTable( "ConsignmentInvoiceLines" );
                entity.HasOne( x => x.Invoice )
                    .WithMany( x => x.Lines )
                    .HasForeignKey( x => x.InvoiceId )
                    .OnDelete( DeleteBehavior.Cascade );
                entity.HasOne( x => x.TransferLine )
                    .WithMany( x => x.InvoiceLines )
                    .HasForeignKey( x => x.TransferLineId )
                    .OnDelete( DeleteBehavior.Restrict );
                entity.Property( x => x.UnitPrice ).HasColumnType( "numeric(12,2)" );
                entity.Property( x => x.VatRatePercent ).HasColumnType( "numeric(7,2)" );
                entity.HasIndex( x => x.InvoiceId );
                entity.HasIndex( x => x.TransferLineId );
            } );
        }
    }
}
