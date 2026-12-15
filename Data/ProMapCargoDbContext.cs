using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Data;

public sealed class ProMapCargoDbContext(DbContextOptions<ProMapCargoDbContext> options) :
    IdentityDbContext<ApplicationUser, ApplicationRole, Guid>(options)
{
    public DbSet<WaitingEvent> WaitingEvents => Set<WaitingEvent>();
    public DbSet<BorderCrossing> BorderCrossings => Set<BorderCrossing>();
    public DbSet<RouteCountrySegment> RouteCountrySegments => Set<RouteCountrySegment>();
    public DbSet<TransportCost> TransportCosts => Set<TransportCost>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<TransporterProfile> TransporterProfiles => Set<TransporterProfile>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<TransportOrder> TransportOrders => Set<TransportOrder>();
    public DbSet<TransportStop> TransportStops => Set<TransportStop>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<TripRoute> TripRoutes => Set<TripRoute>();
    public DbSet<RouteDispatch> RouteDispatches => Set<RouteDispatch>();
    public DbSet<VehiclePositionEvent> VehiclePositionEvents => Set<VehiclePositionEvent>();
    public DbSet<DeliveryConfirmation> DeliveryConfirmations => Set<DeliveryConfirmation>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<OperationalAlert> OperationalAlerts => Set<OperationalAlert>();
    public DbSet<RoadRestriction> RoadRestrictions => Set<RoadRestriction>();
    public DbSet<MobileRefreshToken> MobileRefreshTokens => Set<MobileRefreshToken>();
    public DbSet<ComplianceDocument> ComplianceDocuments => Set<ComplianceDocument>();
    public DbSet<VehicleLogEntry> VehicleLogEntries => Set<VehicleLogEntry>();
    public DbSet<TrailerAssignment> TrailerAssignments => Set<TrailerAssignment>();
    public DbSet<ModerationRequest> ModerationRequests => Set<ModerationRequest>();
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<DriverChatMessage> DriverChatMessages => Set<DriverChatMessage>();
    public DbSet<UserMessage> UserMessages => Set<UserMessage>();
    public DbSet<TelematicsLink> TelematicsLinks => Set<TelematicsLink>();
    public DbSet<VehicleTelematics> VehicleTelematics => Set<VehicleTelematics>();
    public DbSet<VehicleFuelSample> VehicleFuelSamples => Set<VehicleFuelSample>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<OrderTrackingLink> OrderTrackingLinks => Set<OrderTrackingLink>();
    public DbSet<VehicleCheck> VehicleChecks => Set<VehicleCheck>();
    public DbSet<MailAccount> MailAccounts => Set<MailAccount>();
    public DbSet<MailFolder> MailFolders => Set<MailFolder>();
    public DbSet<MailMessage> MailMessages => Set<MailMessage>();
    public DbSet<SentSettings> SentSettings => Set<SentSettings>();
    public DbSet<SentDeclaration> SentDeclarations => Set<SentDeclaration>();
    public DbSet<TransportPermit> TransportPermits => Set<TransportPermit>();
    public DbSet<RmpdDeclaration> RmpdDeclarations => Set<RmpdDeclaration>();
    public DbSet<TollRate> TollRates => Set<TollRate>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<WebhookOrderState> WebhookOrderStates => Set<WebhookOrderState>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasPostgresExtension("postgis");
        b.Entity<Company>().HasKey(x => x.Id);
        b.Entity<TransporterProfile>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IsInvoiceIssuer });
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.LegalName).HasMaxLength(300);
            e.Property(x => x.TaxNumber).HasMaxLength(40);
            e.Property(x => x.CountryCode).HasMaxLength(2);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.DispatchPhone).HasMaxLength(40);
            e.Property(x => x.RegistrationNumber).HasMaxLength(40);
            e.Property(x => x.BankAccount).HasMaxLength(60);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.InvoiceNote).HasMaxLength(1000);
            e.Property(x => x.SignerFirstName).HasMaxLength(100);
            e.Property(x => x.SignerLastName).HasMaxLength(100);
            e.Property(x => x.CarrierKey).HasMaxLength(2048);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ApplicationUser>().HasIndex(x => x.CompanyId);
        b.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.Permission });

        EntityTypeBuilder[] builders = [
            b.Entity<WaitingEvent>(),
            b.Entity<BorderCrossing>(),
            b.Entity<RouteCountrySegment>(),
            b.Entity<TransportCost>(),
            b.Entity<Driver>(),
            b.Entity<Vehicle>(),
            b.Entity<TransportOrder>(),
            b.Entity<TransportStop>(),
            b.Entity<Trip>(),
            b.Entity<TripRoute>(),
            b.Entity<RouteDispatch>(),
            b.Entity<VehiclePositionEvent>(),
            b.Entity<DeliveryConfirmation>(),
            b.Entity<AuditLog>(),
            b.Entity<OperationalAlert>(),
            b.Entity<ComplianceDocument>(),
            b.Entity<VehicleLogEntry>(),
            b.Entity<TrailerAssignment>(),
            b.Entity<ModerationRequest>(),
            b.Entity<StoredFile>(),
            b.Entity<DriverChatMessage>()
        ];

        foreach (var e in builders)
        {
            e.HasIndex("CompanyId");
        }

        b.Entity<Vehicle>().HasIndex(x => new { x.CompanyId, x.Registration }).IsUnique();
        b.Entity<Vehicle>().Property(x => x.PaymentCards).HasColumnType("text[]").HasDefaultValueSql("ARRAY[]::text[]");
        b.Entity<TransportOrder>().HasIndex(x => new { x.CompanyId, x.OrderNumber }).IsUnique();
        b.Entity<ComplianceDocument>().HasIndex(x => x.VehicleId);
        b.Entity<VehicleLogEntry>().HasIndex(x => x.VehicleId);
        b.Entity<TrailerAssignment>().HasIndex(x => x.VehicleId);
        b.Entity<ModerationRequest>().HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
        b.Entity<TransportCost>().HasIndex(x => new { x.CompanyId, x.ClientId }).IsUnique().HasFilter("client_id IS NOT NULL");

        b.Entity<UserMessage>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.AttachmentName).HasMaxLength(255);
            e.Property(x => x.AttachmentContentType).HasMaxLength(100);
            e.HasIndex(x => new { x.CompanyId, x.SenderUserId, x.RecipientUserId, x.CreatedAt });
            e.HasIndex(x => new { x.RecipientUserId, x.ReadAt });
        });

        b.Entity<TelematicsLink>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => new { x.CompanyId, x.TokenHash }).IsUnique();
            e.Property(x => x.Provider).HasMaxLength(40);
            // Encrypted with Data Protection: longer than the token itself.
            e.Property(x => x.Token).HasMaxLength(2048);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.TokenTail).HasMaxLength(16);
            e.Property(x => x.Label).HasMaxLength(200);
        });

        b.Entity<VehicleTelematics>(e =>
        {
            e.HasKey(x => x.VehicleId);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => x.LinkId);
            e.Property(x => x.ExternalName).HasMaxLength(100);
            e.Property(x => x.DriverName).HasMaxLength(200);
        });

        b.Entity<RoadRestriction>(e =>
        {
            e.ToTable("road_restrictions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Geometry).HasColumnType("geometry(Geometry,4326)");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
        });

        b.Entity<MobileRefreshToken>(e =>
        {
            e.ToTable("mobile_refresh_tokens");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => new { x.UserId, x.ExpiresAt });
        });

        b.Entity<VehicleFuelSample>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.VehicleId, x.At }).IsDescending(false, true);
            e.HasIndex(x => x.CompanyId);
            e.Property(x => x.FuelLiters).HasPrecision(9, 2);
            e.Property(x => x.OdometerKm).HasPrecision(12, 2);
        });

        b.Entity<Customer>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CompanyId, x.NameKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.TaxId });
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameKey).HasMaxLength(200);
            e.Property(x => x.TaxId).HasMaxLength(40);
            e.Property(x => x.RegistrationNumber).HasMaxLength(40);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CountryCode).HasMaxLength(2);
        });
        b.Entity<TransportOrder>().HasIndex(x => x.CustomerId);
        b.Entity<Invoice>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Sequence }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.DueDate });
            e.HasIndex(x => x.CustomerId);
            e.Property(x => x.Number).HasMaxLength(30);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.VatRate).HasPrecision(5, 2);
            e.Property(x => x.NetAmount).HasPrecision(14, 2);
            e.Property(x => x.VatAmount).HasPrecision(14, 2);
            e.Property(x => x.TotalAmount).HasPrecision(14, 2);
        });
        b.Entity<VehicleCheck>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.VehicleId, x.At }).IsDescending(false, true);
            e.HasIndex(x => x.DriverId);
        });
        b.Entity<OrderTrackingLink>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.TransportOrderId);
            e.Property(x => x.Token).HasMaxLength(64);
        });
        b.Entity<InvoiceLine>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.InvoiceId);
            e.HasIndex(x => x.TransportOrderId);
            e.Property(x => x.Quantity).HasPrecision(12, 3);
            e.Property(x => x.UnitPrice).HasPrecision(14, 2);
            e.Property(x => x.Amount).HasPrecision(14, 2);
        });

        // Mail (2026-12-11): accounts per user, synced folders, cached headers (bodies on first open).
        b.Entity<MailAccount>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => new { x.UserId, x.Address }).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(320);
            e.Property(x => x.Provider).HasMaxLength(20);
            e.Property(x => x.ImapHost).HasMaxLength(255);
            e.Property(x => x.SmtpHost).HasMaxLength(255);
            e.Property(x => x.UserName).HasMaxLength(320);
            e.Property(x => x.ProtectedPassword).HasMaxLength(2048);
            e.Property(x => x.ImapSecurity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SmtpSecurity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        b.Entity<MailFolder>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.AccountId, x.FullName }).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(500);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.SpecialUse).HasMaxLength(20);
        });
        b.Entity<MailMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.FolderId, x.Uid }).IsUnique();
            e.HasIndex(x => new { x.AccountId, x.Date }).IsDescending(false, true);
            e.Property(x => x.MessageId).HasMaxLength(998);
            e.Property(x => x.InReplyTo).HasMaxLength(998);
            e.Property(x => x.FromName).HasMaxLength(320);
            e.Property(x => x.FromAddress).HasMaxLength(320);
            e.Property(x => x.Subject).HasMaxLength(1000);
            e.Property(x => x.Snippet).HasMaxLength(300);
        });

        // Company toll rates (2026-12-15): EUR/km per country, optionally per axles and emission class.
        b.Entity<TollRate>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CountryCode).HasMaxLength(2);
            e.Property(x => x.EmissionClass).HasMaxLength(20);
            e.Property(x => x.EurPerKm).HasPrecision(8, 4);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.CompanyId, x.CountryCode });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });

        // Public API and webhooks for customers' TMS/ERP (2026-12-15).
        b.Entity<ApiKey>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Prefix).HasMaxLength(16);
            e.Property(x => x.KeyHash).HasMaxLength(64);
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.HasIndex(x => x.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<WebhookEndpoint>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Url).HasMaxLength(1000);
            e.Property(x => x.Secret).HasMaxLength(2048);
            e.HasIndex(x => x.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<WebhookDelivery>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Event).HasMaxLength(50);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.EndpointId, x.CreatedAt });
            e.HasOne<WebhookEndpoint>().WithMany().HasForeignKey(x => x.EndpointId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<WebhookOrderState>(e =>
        {
            e.HasKey(x => x.TransportOrderId);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.HasIndex(x => x.CompanyId);
        });

        // Polish SENT (2026-12-14): PUESC connection per company, one notification per order.
        b.Entity<SentSettings>(e =>
        {
            e.HasKey(x => x.CompanyId);
            e.Property(x => x.TransporterProfileId);
            e.HasOne<TransporterProfile>().WithMany().HasForeignKey(x => x.TransporterProfileId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Username).HasMaxLength(200);
            e.Property(x => x.Password).HasMaxLength(2048);
            e.Property(x => x.CarrierName).HasMaxLength(512);
            e.Property(x => x.IdentityType).HasMaxLength(10);
            e.Property(x => x.IdentityNumber).HasMaxLength(40);
            e.Property(x => x.Street).HasMaxLength(200);
            e.Property(x => x.HouseNumber).HasMaxLength(20);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.FailoverEmail).HasMaxLength(320);
            e.Property(x => x.SignerFirstName).HasMaxLength(100);
            e.Property(x => x.SignerLastName).HasMaxLength(100);
        });
        b.Entity<SentDeclaration>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => x.TransportOrderId);
            e.HasIndex(x => new { x.CompanyId, x.SentNumber }).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.SentNumber).HasMaxLength(18);
            e.Property(x => x.CarrierKey).HasMaxLength(2048);
            e.Property(x => x.DocumentType).HasMaxLength(20);
            e.Property(x => x.DocumentNumber).HasMaxLength(70);
            e.Property(x => x.BorderPlace).HasMaxLength(256);
            e.Property(x => x.BorderRoad).HasMaxLength(10);
            e.Property(x => x.DriverKey).HasMaxLength(20);
            e.Property(x => x.StatusMessage).HasMaxLength(2000);
            e.Property(x => x.SentDataHash).HasMaxLength(64);
            e.Property(x => x.SysRef).HasMaxLength(100);
            e.Property(x => x.LastResponseType).HasMaxLength(20);
        });
        b.Entity<Vehicle>().Property(x => x.SentGeoLocatorNumber).HasMaxLength(20);
        b.Entity<Vehicle>().Property(x => x.SentFailoverLocatorNumber).HasMaxLength(20);

        // RMPD (2026-12-15): the carrier's own notification of a carriage through Poland.
        b.Entity<TransportPermit>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CompanyId);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(32);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Notes).HasMaxLength(500);
        });
        b.Entity<RmpdDeclaration>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => x.TransportOrderId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => new { x.CompanyId, x.RmpdNumber }).IsUnique().HasFilter("\"rmpd_number\" IS NOT NULL");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.TransportType).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.PermitType).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.StatusMessage).HasMaxLength(2000);
            e.Property(x => x.RmpdNumber).HasMaxLength(18);
            e.Property(x => x.CarrierKey).HasMaxLength(2048);
            e.Property(x => x.RemoteStatus).HasMaxLength(40);
            e.Property(x => x.NotObligedLegalBase).HasMaxLength(200);
            e.Property(x => x.PreviousRmpdNumber).HasMaxLength(18);
            e.Property(x => x.CountryLoad).HasMaxLength(2);
            e.Property(x => x.CountryUnload).HasMaxLength(2);
            e.Property(x => x.DocumentType).HasMaxLength(32);
            e.Property(x => x.DocumentNumber).HasMaxLength(32);
            e.Property(x => x.TruckCountry).HasMaxLength(2);
            e.Property(x => x.TrailerCountry).HasMaxLength(2);
            e.Property(x => x.Comments).HasMaxLength(5000);
            e.Property(x => x.SentDataHash).HasMaxLength(64);
            e.Property(x => x.SysRef).HasMaxLength(100);
            e.Property(x => x.LastResponseType).HasMaxLength(20);
            foreach (var party in new[] { nameof(RmpdDeclaration.Sender), nameof(RmpdDeclaration.Recipient) })
            {
                e.OwnsOne(typeof(RmpdParty), party, o =>
                {
                    o.Property(nameof(RmpdParty.Name)).HasMaxLength(300);
                    o.Property(nameof(RmpdParty.IdentityType)).HasMaxLength(10);
                    o.Property(nameof(RmpdParty.IdentityNumber)).HasMaxLength(32);
                    o.Property(nameof(RmpdParty.Street)).HasMaxLength(80);
                    o.Property(nameof(RmpdParty.HouseNumber)).HasMaxLength(10);
                    o.Property(nameof(RmpdParty.City)).HasMaxLength(60);
                    o.Property(nameof(RmpdParty.PostalCode)).HasMaxLength(9);
                    o.Property(nameof(RmpdParty.Country)).HasMaxLength(2);
                });
                e.Navigation(party).IsRequired();
            }

            foreach (var border in new[] { nameof(RmpdDeclaration.Entry), nameof(RmpdDeclaration.Exit) })
            {
                e.OwnsOne(typeof(RmpdBorder), border, o =>
                {
                    o.Property(nameof(RmpdBorder.Place)).HasMaxLength(255);
                    o.Property(nameof(RmpdBorder.Road)).HasMaxLength(32);
                    o.Property(nameof(RmpdBorder.Province)).HasMaxLength(2);
                });
                e.Navigation(border).IsRequired();
            }

            foreach (var place in new[] { nameof(RmpdDeclaration.StartInPoland), nameof(RmpdDeclaration.EndInPoland) })
            {
                e.OwnsOne(typeof(RmpdPlace), place, o =>
                {
                    o.Property(nameof(RmpdPlace.Street)).HasMaxLength(80);
                    o.Property(nameof(RmpdPlace.HouseNumber)).HasMaxLength(10);
                    o.Property(nameof(RmpdPlace.City)).HasMaxLength(60);
                    o.Property(nameof(RmpdPlace.PostalCode)).HasMaxLength(9);
                    o.Property(nameof(RmpdPlace.Province)).HasMaxLength(2);
                });
                e.Navigation(place).IsRequired();
            }
        });

        ProMapCargoRelationships.Apply(b);
    }
}
