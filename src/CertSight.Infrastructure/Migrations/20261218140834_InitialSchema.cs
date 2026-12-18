using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MspAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MspAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ServerSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    PublicRegistrationEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    RegistrationEnabledOverride = table.Column<bool>(type: "boolean", nullable: true),
                    AllowPrivateAddressesOverride = table.Column<bool>(type: "boolean", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServerSettings", x => x.Id);
                    table.CheckConstraint("CK_ServerSettings_Singleton", "\"Id\" = 1");
                });

            migrationBuilder.CreateTable(
                name: "WorkerControls",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PausedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RestartRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CycleRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PruneRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerControls", x => x.Name);
                });

            migrationBuilder.CreateTable(
                name: "WorkerHeartbeats",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BeatIntervalSeconds = table.Column<int>(type: "integer", nullable: false),
                    PollIntervalSeconds = table.Column<int>(type: "integer", nullable: false),
                    IsBusy = table.Column<bool>(type: "boolean", nullable: false),
                    Host = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LastCycleAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastCycleChecks = table.Column<int>(type: "integer", nullable: false),
                    LastCycleDurationMs = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastPruneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastPruneDeleted = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerHeartbeats", x => x.Name);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisabledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    MustChangePassword = table.Column<bool>(type: "boolean", nullable: false),
                    LastSignInAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    SecurityStamp = table.Column<string>(type: "text", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                    table.UniqueConstraint("AK_AspNetUsers_MspAccountId_Id", x => new { x.MspAccountId, x.Id });
                    table.ForeignKey(
                        name: "FK_AspNetUsers_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MonitoringSettings",
                columns: table => new
                {
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckIntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    SslEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    DnsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    RegistrationEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    NotificationsEnabledOverride = table.Column<bool>(type: "boolean", nullable: true),
                    RetentionPeriodOverride = table.Column<TimeSpan>(type: "interval", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringSettings", x => x.MspAccountId);
                    table.ForeignKey(
                        name: "FK_MonitoringSettings_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Organizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    LegalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RegistrationNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ContactEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    ContactPhone = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Website = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    AddressLine1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AddressLine2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PostalCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    City = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Country = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    NotificationRecipients = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizations", x => x.Id);
                    table.UniqueConstraint("AK_Organizations_MspAccountId_Id", x => new { x.MspAccountId, x.Id });
                    table.ForeignKey(
                        name: "FK_Organizations_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SmtpSettings",
                columns: table => new
                {
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false),
                    Security = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Sender = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    SenderName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Username = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    ProtectedPassword = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmtpSettings", x => x.MspAccountId);
                    table.ForeignKey(
                        name: "FK_SmtpSettings_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "text", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MonitoredDomains",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Hostname = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false),
                    RegistrableDomain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CheckRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoredDomains", x => x.Id);
                    table.UniqueConstraint("AK_MonitoredDomains_MspAccountId_Id", x => new { x.MspAccountId, x.Id });
                    table.ForeignKey(
                        name: "FK_MonitoredDomains_Organizations_MspAccountId_OrganizationId",
                        columns: x => new { x.MspAccountId, x.OrganizationId },
                        principalTable: "Organizations",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NotificationMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastAttemptFailed = table.Column<bool>(type: "boolean", nullable: false),
                    LastFailure = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    AbandonedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationMessages", x => x.Id);
                    table.CheckConstraint("CK_NotificationMessages_Lease", "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_NotificationMessages_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NotificationMessages_Organizations_MspAccountId_Organizatio~",
                        columns: x => new { x.MspAccountId, x.OrganizationId },
                        principalTable: "Organizations",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationMemberships",
                columns: table => new
                {
                    AppUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationMemberships", x => new { x.AppUserId, x.OrganizationId });
                    table.ForeignKey(
                        name: "FK_OrganizationMemberships_AspNetUsers_MspAccountId_AppUserId",
                        columns: x => new { x.MspAccountId, x.AppUserId },
                        principalTable: "AspNetUsers",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrganizationMemberships_Organizations_MspAccountId_Organiza~",
                        columns: x => new { x.MspAccountId, x.OrganizationId },
                        principalTable: "Organizations",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Alerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Alerts_MonitoredDomains_MspAccountId_MonitoredDomainId",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DnsRecordSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Records = table.Column<string[]>(type: "text[]", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Changes = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DnsRecordSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DnsRecordSnapshots_MonitoredDomains_MspAccountId_MonitoredD~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DomainMonitors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DomainMonitors", x => x.Id);
                    table.CheckConstraint("CK_DomainMonitors_Interval", "\"IntervalMinutes\" BETWEEN 15 AND 10080");
                    table.CheckConstraint("CK_DomainMonitors_Kind", "\"Kind\" IN ('Ssl', 'Dns', 'Registration')");
                    table.CheckConstraint("CK_DomainMonitors_Lease", "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_DomainMonitors_MonitoredDomains_MspAccountId_MonitoredDomai~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DomainRegistrationSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Registrar = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Statuses = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DomainRegistrationSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DomainRegistrationSnapshots_MonitoredDomains_MspAccountId_M~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SslCertificateSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Subject = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Issuer = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    NotBefore = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NotAfter = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Thumbprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SubjectAlternativeNames = table.Column<string[]>(type: "text[]", nullable: false),
                    ChainValid = table.Column<bool>(type: "boolean", nullable: false),
                    ChainStatus = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    HostnameMatches = table.Column<bool>(type: "boolean", nullable: false),
                    CertificateChanged = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SslCertificateSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SslCertificateSnapshots_MonitoredDomains_MspAccountId_Monit~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "AspNetRoles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[,]
                {
                    { new Guid("51cf96d2-0710-4620-b9fb-87b3d8da940e"), "51cf96d2-0710-4620-b9fb-87b3d8da940e", "MspAdmin", "MSPADMIN" },
                    { new Guid("7fd8e184-874f-4d02-a734-e4f142c8c20a"), "7fd8e184-874f-4d02-a734-e4f142c8c20a", "ClientUser", "CLIENTUSER" },
                    { new Guid("90d20775-061f-4796-978f-8a737dcb0939"), "90d20775-061f-4796-978f-8a737dcb0939", "MspOperator", "MSPOPERATOR" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_MonitoredDomainId_Type",
                table: "Alerts",
                columns: new[] { "MonitoredDomainId", "Type" },
                unique: true,
                filter: "\"State\" <> 'Resolved'");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_MspAccountId_MonitoredDomainId",
                table: "Alerts",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_MspAccountId_State",
                table: "Alerts",
                columns: new[] { "MspAccountId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DnsRecordSnapshots_MonitoredDomainId_CheckedAt",
                table: "DnsRecordSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DnsRecordSnapshots_MspAccountId_MonitoredDomainId",
                table: "DnsRecordSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_IsEnabled_NextRunAt",
                table: "DomainMonitors",
                columns: new[] { "IsEnabled", "NextRunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_MonitoredDomainId_Kind",
                table: "DomainMonitors",
                columns: new[] { "MonitoredDomainId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_MspAccountId_MonitoredDomainId",
                table: "DomainMonitors",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainRegistrationSnapshots_MonitoredDomainId_CheckedAt",
                table: "DomainRegistrationSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainRegistrationSnapshots_MspAccountId_MonitoredDomainId",
                table: "DomainRegistrationSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoredDomains_MspAccountId_OrganizationId",
                table: "MonitoredDomains",
                columns: new[] { "MspAccountId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoredDomains_OrganizationId_Hostname_Port",
                table: "MonitoredDomains",
                columns: new[] { "OrganizationId", "Hostname", "Port" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationMessages_MspAccountId_OrganizationId",
                table: "NotificationMessages",
                columns: new[] { "MspAccountId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationMessages_SentAt_NextAttemptAt",
                table: "NotificationMessages",
                columns: new[] { "SentAt", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationMemberships_MspAccountId_AppUserId",
                table: "OrganizationMemberships",
                columns: new[] { "MspAccountId", "AppUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationMemberships_MspAccountId_OrganizationId",
                table: "OrganizationMemberships",
                columns: new[] { "MspAccountId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SslCertificateSnapshots_MonitoredDomainId_CheckedAt",
                table: "SslCertificateSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SslCertificateSnapshots_MspAccountId_MonitoredDomainId",
                table: "SslCertificateSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Alerts");

            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "DnsRecordSnapshots");

            migrationBuilder.DropTable(
                name: "DomainMonitors");

            migrationBuilder.DropTable(
                name: "DomainRegistrationSnapshots");

            migrationBuilder.DropTable(
                name: "MonitoringSettings");

            migrationBuilder.DropTable(
                name: "NotificationMessages");

            migrationBuilder.DropTable(
                name: "OrganizationMemberships");

            migrationBuilder.DropTable(
                name: "ServerSettings");

            migrationBuilder.DropTable(
                name: "SmtpSettings");

            migrationBuilder.DropTable(
                name: "SslCertificateSnapshots");

            migrationBuilder.DropTable(
                name: "WorkerControls");

            migrationBuilder.DropTable(
                name: "WorkerHeartbeats");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "MonitoredDomains");

            migrationBuilder.DropTable(
                name: "Organizations");

            migrationBuilder.DropTable(
                name: "MspAccounts");
        }
    }
}
