using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Uams.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The UAMS database keeps PostGIS available as a platform extension; UAMS domain tables remain relational.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS postgis;");
            migrationBuilder.EnsureSchema(
                name: "authorization");

            migrationBuilder.EnsureSchema(
                name: "applications");

            migrationBuilder.EnsureSchema(
                name: "audit");

            migrationBuilder.EnsureSchema(
                name: "security");

            migrationBuilder.EnsureSchema(
                name: "oauth");

            migrationBuilder.EnsureSchema(
                name: "identity");

            migrationBuilder.EnsureSchema(
                name: "integration");

            migrationBuilder.EnsureSchema(
                name: "configuration");

            migrationBuilder.EnsureSchema(
                name: "sessions");

            migrationBuilder.EnsureSchema(
                name: "delegation");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "activity_alerts",
                schema: "audit",
                columns: table => new
                {
                    threshold_count = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sent_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_activity_alerts", x => x.threshold_count);
                });

            migrationBuilder.CreateTable(
                name: "activity_log",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "text", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subsystem_title = table.Column<string>(type: "text", nullable: false),
                    action_type = table.Column<string>(type: "text", nullable: false),
                    form = table.Column<string>(type: "text", nullable: false),
                    selected_option = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: false),
                    computer_name = table.Column<string>(type: "text", nullable: true),
                    computer_user = table.Column<string>(type: "text", nullable: true),
                    ip_address = table.Column<string>(type: "text", nullable: true),
                    os_type = table.Column<string>(type: "text", nullable: true),
                    os_version = table.Column<string>(type: "text", nullable: true),
                    trace_id = table.Column<string>(type: "text", nullable: true),
                    prev_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_activity_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "allowed_ip_ranges",
                schema: "security",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_ip = table.Column<string>(type: "text", nullable: false),
                    end_ip = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_allowed_ip_ranges", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "applications",
                schema: "oauth",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    application_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    client_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    client_secret = table.Column<string>(type: "text", nullable: true),
                    client_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    consent_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    display_names = table.Column<string>(type: "text", nullable: true),
                    json_web_key_set = table.Column<string>(type: "text", nullable: true),
                    permissions = table.Column<string>(type: "text", nullable: true),
                    post_logout_redirect_uris = table.Column<string>(type: "text", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    redirect_uris = table.Column<string>(type: "text", nullable: true),
                    requirements = table.Column<string>(type: "text", nullable: true),
                    settings = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_applications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "change_log",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    change_type = table.Column<string>(type: "text", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_username = table.Column<string>(type: "text", nullable: false),
                    subject_type = table.Column<string>(type: "text", nullable: false),
                    subject_id = table.Column<string>(type: "text", nullable: true),
                    subject_title = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    details_json = table.Column<string>(type: "text", nullable: true),
                    trace_id = table.Column<string>(type: "text", nullable: true),
                    prev_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_change_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "external_identities",
                schema: "identity",
                columns: table => new
                {
                    login_provider = table.Column<string>(type: "text", nullable: false),
                    provider_key = table.Column<string>(type: "text", nullable: false),
                    provider_display_name = table.Column<string>(type: "text", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_identities", x => new { x.login_provider, x.provider_key });
                });

            migrationBuilder.CreateTable(
                name: "inbox_messages",
                schema: "integration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    received_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    processed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "login_log",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "text", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subsystem_title = table.Column<string>(type: "text", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_type = table.Column<string>(type: "text", nullable: false),
                    result = table.Column<string>(type: "text", nullable: false),
                    failure_reason = table.Column<string>(type: "text", nullable: true),
                    exit_type = table.Column<string>(type: "text", nullable: true),
                    exit_reason = table.Column<string>(type: "text", nullable: true),
                    computer_name = table.Column<string>(type: "text", nullable: true),
                    computer_user = table.Column<string>(type: "text", nullable: true),
                    ip_address = table.Column<string>(type: "text", nullable: true),
                    os_type = table.Column<string>(type: "text", nullable: true),
                    os_version = table.Column<string>(type: "text", nullable: true),
                    user_agent = table.Column<string>(type: "text", nullable: true),
                    prev_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_login_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "organization_settings",
                schema: "configuration",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    organization_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    admin_mobile = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    session_validity_hours = table.Column<int>(type: "integer", nullable: false),
                    idle_timeout_minutes = table.Column<int>(type: "integer", nullable: false),
                    otp_validity_minutes = table.Column<int>(type: "integer", nullable: false),
                    captcha_threshold = table.Column<int>(type: "integer", nullable: false),
                    lockout_threshold = table.Column<int>(type: "integer", nullable: false),
                    origin_wait_minutes = table.Column<int>(type: "integer", nullable: false),
                    require_complex_password = table.Column<bool>(type: "boolean", nullable: false),
                    require_two_factor = table.Column<bool>(type: "boolean", nullable: false),
                    manual_access_update = table.Column<bool>(type: "boolean", nullable: false),
                    sms_sender_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    login_sms_template = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    alert_sms_template = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    enable_organizational_accounts = table.Column<bool>(type: "boolean", nullable: false),
                    enable_editor_workspace = table.Column<bool>(type: "boolean", nullable: false),
                    enable_activity_structure_transfer = table.Column<bool>(type: "boolean", nullable: false),
                    enable_user_activity_logging = table.Column<bool>(type: "boolean", nullable: false),
                    show_error_reports = table.Column<bool>(type: "boolean", nullable: false),
                    use_generic_login_errors = table.Column<bool>(type: "boolean", nullable: false),
                    enable_windows_workstation_account_option = table.Column<bool>(type: "boolean", nullable: false),
                    version_notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organization_settings", x => x.id);
                    table.CheckConstraint("ck_settings_singleton", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "origin_failures",
                schema: "security",
                columns: table => new
                {
                    origin = table.Column<string>(type: "text", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    blocked_until_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_origin_failures", x => x.origin);
                });

            migrationBuilder.CreateTable(
                name: "outbox_events",
                schema: "integration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    correlation_id = table.Column<string>(type: "text", nullable: false),
                    aggregate_id = table.Column<string>(type: "text", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    processed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_attempt_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    dead_lettered_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_sequences",
                schema: "integration",
                columns: table => new
                {
                    aggregate_type = table.Column<string>(type: "text", nullable: false),
                    last_sequence = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_sequences", x => x.aggregate_type);
                });

            migrationBuilder.CreateTable(
                name: "scopes",
                schema: "oauth",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    descriptions = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    display_names = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    resources = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scopes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sms_messages",
                schema: "integration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    phone_number = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    provider_message_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sms_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subsystems",
                schema: "applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    requires_editor = table.Column<bool>(type: "boolean", nullable: false),
                    root_activity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subsystems", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "system_errors",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    trace_id = table.Column<string>(type: "text", nullable: false),
                    computer_name = table.Column<string>(type: "text", nullable: true),
                    computer_user = table.Column<string>(type: "text", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "text", nullable: true),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subsystem_title = table.Column<string>(type: "text", nullable: true),
                    section = table.Column<string>(type: "text", nullable: false),
                    error_description = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_system_errors", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "user_claims",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_type = table.Column<string>(type: "text", nullable: true),
                    claim_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_claims", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "user_tokens",
                schema: "identity",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    login_provider = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                });

            migrationBuilder.CreateTable(
                name: "authorizations",
                schema: "oauth",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    application_id = table.Column<string>(type: "text", nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    scopes = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_authorizations", x => x.id);
                    table.ForeignKey(
                        name: "FK_authorizations_applications_application_id",
                        column: x => x.application_id,
                        principalSchema: "oauth",
                        principalTable: "applications",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "activities",
                schema: "applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    category = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_login_activity = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    path = table.Column<string>(type: "ltree", nullable: false),
                    is_regional = table.Column<bool>(type: "boolean", nullable: false),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_activities", x => x.id);
                    table.CheckConstraint("ck_activities_not_self_parent", "parent_id IS NULL OR parent_id <> id");
                    table.ForeignKey(
                        name: "FK_activities_activities_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "applications",
                        principalTable: "activities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_activities_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "captcha_challenges",
                schema: "security",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_hash = table.Column<string>(type: "text", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    used_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_captcha_challenges", x => x.id);
                    table.ForeignKey(
                        name: "FK_captcha_challenges_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "groups",
                schema: "authorization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name_fa = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_en = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    normalized_name_fa = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_name_en = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_groups", x => x.id);
                    table.ForeignKey(
                        name: "FK_groups_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                schema: "authorization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name_fa = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_en = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    normalized_name_fa = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_name_en = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roles", x => x.id);
                    table.ForeignKey(
                        name: "FK_roles_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_editor = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_super_admin = table.Column<bool>(type: "boolean", nullable: false),
                    is_system_account = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    normalized_user_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: true),
                    security_stamp = table.Column<string>(type: "text", nullable: true),
                    concurrency_stamp = table.Column<string>(type: "text", nullable: true),
                    phone_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    access_failed_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.ForeignKey(
                        name: "FK_users_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tokens",
                schema: "oauth",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    application_id = table.Column<string>(type: "text", nullable: true),
                    authorization_id = table.Column<string>(type: "text", nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expiration_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    payload = table.Column<string>(type: "text", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    redemption_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reference_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    type = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tokens", x => x.id);
                    table.ForeignKey(
                        name: "FK_tokens_applications_application_id",
                        column: x => x.application_id,
                        principalSchema: "oauth",
                        principalTable: "applications",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tokens_authorizations_authorization_id",
                        column: x => x.authorization_id,
                        principalSchema: "oauth",
                        principalTable: "authorizations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "group_permissions",
                schema: "authorization",
                columns: table => new
                {
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effect = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    include_descendants = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_permissions", x => new { x.group_id, x.activity_id });
                    table.ForeignKey(
                        name: "FK_group_permissions_activities_activity_id",
                        column: x => x.activity_id,
                        principalSchema: "applications",
                        principalTable: "activities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_group_permissions_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "authorization",
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "group_roles",
                schema: "authorization",
                columns: table => new
                {
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_roles", x => new { x.group_id, x.role_id });
                    table.ForeignKey(
                        name: "FK_group_roles_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "authorization",
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_group_roles_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "authorization",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "role_permissions",
                schema: "authorization",
                columns: table => new
                {
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    granted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_permissions", x => new { x.role_id, x.activity_id });
                    table.ForeignKey(
                        name: "FK_role_permissions_activities_activity_id",
                        column: x => x.activity_id,
                        principalSchema: "applications",
                        principalTable: "activities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_role_permissions_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "authorization",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "access_dirty",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    marked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    security_critical = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_dirty", x => new { x.user_id, x.subsystem_id });
                    table.ForeignKey(
                        name: "FK_access_dirty_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "effective_access",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    access_version = table.Column<long>(type: "bigint", nullable: false),
                    computed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    computed_mode = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_effective_access", x => new { x.user_id, x.subsystem_id });
                    table.ForeignKey(
                        name: "FK_effective_access_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "login_failures",
                schema: "security",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    is_locked = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_login_failures", x => new { x.user_id, x.subsystem_id });
                    table.ForeignKey(
                        name: "FK_login_failures_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "otp_challenges",
                schema: "security",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_hash = table.Column<string>(type: "text", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    consumed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    invalidated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_otp_challenges", x => x.id);
                    table.ForeignKey(
                        name: "FK_otp_challenges_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_activity_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_heartbeat_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    terminated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    termination_reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    client_ip = table.Column<string>(type: "text", nullable: true),
                    user_agent = table.Column<string>(type: "text", nullable: true),
                    computer_name = table.Column<string>(type: "text", nullable: false),
                    computer_user = table.Column<string>(type: "text", nullable: false),
                    os_type = table.Column<string>(type: "text", nullable: false),
                    os_version = table.Column<string>(type: "text", nullable: false),
                    replaced_previous = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessions", x => x.id);
                    table.ForeignKey(
                        name: "FK_sessions_subsystems_subsystem_id",
                        column: x => x.subsystem_id,
                        principalSchema: "applications",
                        principalTable: "subsystems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sessions_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subsystem_managers",
                schema: "delegation",
                columns: table => new
                {
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    appointed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subsystem_managers", x => new { x.subsystem_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_subsystem_managers_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_groups",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_groups", x => new { x.user_id, x.group_id });
                    table.ForeignKey(
                        name: "FK_user_groups_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "authorization",
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_groups_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_permissions",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effect = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    include_descendants = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_permissions", x => new { x.user_id, x.activity_id });
                    table.ForeignKey(
                        name: "FK_user_permissions_activities_activity_id",
                        column: x => x.activity_id,
                        principalSchema: "applications",
                        principalTable: "activities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_permissions_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_roles", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "FK_user_roles_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "authorization",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_roles_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "effective_permissions",
                schema: "authorization",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subsystem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    has_permission = table.Column<bool>(type: "boolean", nullable: false),
                    is_activity_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_menu_visible = table.Column<bool>(type: "boolean", nullable: false),
                    can_execute = table.Column<bool>(type: "boolean", nullable: false),
                    is_denied = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_effective_permissions", x => new { x.user_id, x.subsystem_id, x.activity_id });
                    table.ForeignKey(
                        name: "FK_effective_permissions_effective_access_user_id_subsystem_id",
                        columns: x => new { x.user_id, x.subsystem_id },
                        principalSchema: "authorization",
                        principalTable: "effective_access",
                        principalColumns: new[] { "user_id", "subsystem_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_activities_parent_id_sort_order",
                schema: "applications",
                table: "activities",
                columns: new[] { "parent_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_activities_path_gist",
                schema: "applications",
                table: "activities",
                column: "path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ux_activities_child_code",
                schema: "applications",
                table: "activities",
                columns: new[] { "parent_id", "normalized_code" },
                unique: true,
                filter: "parent_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_activities_root_code",
                schema: "applications",
                table: "activities",
                columns: new[] { "subsystem_id", "normalized_code" },
                unique: true,
                filter: "parent_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_activity_log_occurred_at_utc",
                schema: "audit",
                table: "activity_log",
                column: "occurred_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_activity_log_user_id",
                schema: "audit",
                table: "activity_log",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_applications_client_id",
                schema: "oauth",
                table: "applications",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_authorizations_application_id_status_subject_type",
                schema: "oauth",
                table: "authorizations",
                columns: new[] { "application_id", "status", "subject", "type" });

            migrationBuilder.CreateIndex(
                name: "IX_captcha_challenges_expires_at_utc",
                schema: "security",
                table: "captcha_challenges",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_captcha_challenges_subsystem_id",
                schema: "security",
                table: "captcha_challenges",
                column: "subsystem_id");

            migrationBuilder.CreateIndex(
                name: "IX_change_log_actor_user_id",
                schema: "audit",
                table: "change_log",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_change_log_occurred_at_utc",
                schema: "audit",
                table: "change_log",
                column: "occurred_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_group_permissions_activity_id",
                schema: "authorization",
                table: "group_permissions",
                column: "activity_id");

            migrationBuilder.CreateIndex(
                name: "IX_group_roles_role_id",
                schema: "authorization",
                table: "group_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "IX_groups_subsystem_id",
                schema: "authorization",
                table: "groups",
                column: "subsystem_id");

            migrationBuilder.CreateIndex(
                name: "ux_groups_name_en",
                schema: "authorization",
                table: "groups",
                column: "normalized_name_en",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_groups_name_fa",
                schema: "authorization",
                table: "groups",
                column: "normalized_name_fa",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_inbox_event_id",
                schema: "integration",
                table: "inbox_messages",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_login_log_occurred_at_utc",
                schema: "audit",
                table: "login_log",
                column: "occurred_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_login_log_session_id",
                schema: "audit",
                table: "login_log",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_login_log_user_id",
                schema: "audit",
                table: "login_log",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_user_id_subsystem_id",
                schema: "security",
                table: "otp_challenges",
                columns: new[] { "user_id", "subsystem_id" });

            migrationBuilder.CreateIndex(
                name: "IX_outbox_events_processed_at_utc_dead_lettered_at_utc_next_at~",
                schema: "integration",
                table: "outbox_events",
                columns: new[] { "processed_at_utc", "dead_lettered_at_utc", "next_attempt_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ux_outbox_event_id",
                schema: "integration",
                table: "outbox_events",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_role_permissions_activity_id",
                schema: "authorization",
                table: "role_permissions",
                column: "activity_id");

            migrationBuilder.CreateIndex(
                name: "IX_roles_subsystem_id",
                schema: "authorization",
                table: "roles",
                column: "subsystem_id");

            migrationBuilder.CreateIndex(
                name: "ux_roles_name_en",
                schema: "authorization",
                table: "roles",
                column: "normalized_name_en",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_roles_name_fa",
                schema: "authorization",
                table: "roles",
                column: "normalized_name_fa",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_scopes_name",
                schema: "oauth",
                table: "scopes",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sessions_last_heartbeat_at_utc",
                schema: "sessions",
                table: "sessions",
                column: "last_heartbeat_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_subsystem_id",
                schema: "sessions",
                table: "sessions",
                column: "subsystem_id");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_terminated_at_utc",
                schema: "sessions",
                table: "sessions",
                column: "terminated_at_utc");

            migrationBuilder.CreateIndex(
                name: "ux_sessions_one_active",
                schema: "sessions",
                table: "sessions",
                columns: new[] { "user_id", "subsystem_id" },
                unique: true,
                filter: "terminated_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_sms_messages_created_at_utc",
                schema: "integration",
                table: "sms_messages",
                column: "created_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_subsystem_managers_user_id",
                schema: "delegation",
                table: "subsystem_managers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_subsystems_normalized_code",
                schema: "applications",
                table: "subsystems",
                column: "normalized_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_system_errors_occurred_at_utc",
                schema: "audit",
                table: "system_errors",
                column: "occurred_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_tokens_application_id_status_subject_type",
                schema: "oauth",
                table: "tokens",
                columns: new[] { "application_id", "status", "subject", "type" });

            migrationBuilder.CreateIndex(
                name: "IX_tokens_authorization_id",
                schema: "oauth",
                table: "tokens",
                column: "authorization_id");

            migrationBuilder.CreateIndex(
                name: "IX_tokens_reference_id",
                schema: "oauth",
                table: "tokens",
                column: "reference_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_user_groups_group_id",
                schema: "authorization",
                table: "user_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "IX_user_permissions_activity_id",
                schema: "authorization",
                table: "user_permissions",
                column: "activity_id");

            migrationBuilder.CreateIndex(
                name: "IX_user_roles_role_id",
                schema: "authorization",
                table: "user_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_subsystem_id",
                schema: "identity",
                table: "users",
                column: "subsystem_id");

            migrationBuilder.CreateIndex(
                name: "ux_users_normalized_username",
                schema: "identity",
                table: "users",
                column: "normalized_user_name",
                unique: true);

            // Tree integrity: path is derived from stable UUID labels and reparenting is rejected to prevent cycles.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION applications.enforce_activity_tree() RETURNS trigger AS $$
                DECLARE parent_path ltree;
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.id <> OLD.id OR NEW.subsystem_id <> OLD.subsystem_id OR NEW.parent_id IS DISTINCT FROM OLD.parent_id THEN
                            RAISE EXCEPTION 'activity reparenting or identity change is not allowed';
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF NEW.parent_id IS NULL THEN
                        NEW.path := ('n' || replace(NEW.id::text, '-', ''))::ltree;
                    ELSE
                        SELECT path INTO parent_path FROM applications.activities WHERE id = NEW.parent_id;
                        IF NOT FOUND THEN
                            RAISE EXCEPTION 'activity parent does not exist';
                        END IF;
                        NEW.path := parent_path || ('n' || replace(NEW.id::text, '-', ''))::ltree;
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER trg_activities_tree BEFORE INSERT OR UPDATE ON applications.activities
                    FOR EACH ROW EXECUTE FUNCTION applications.enforce_activity_tree();
                """);

            // Business audit ledgers are append-only at the database boundary.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit.prevent_mutation() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'audit ledger is append-only';
                END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER trg_login_log_append_only BEFORE UPDATE OR DELETE ON audit.login_log FOR EACH ROW EXECUTE FUNCTION audit.prevent_mutation();
                CREATE TRIGGER trg_activity_log_append_only BEFORE UPDATE OR DELETE ON audit.activity_log FOR EACH ROW EXECUTE FUNCTION audit.prevent_mutation();
                CREATE TRIGGER trg_change_log_append_only BEFORE UPDATE OR DELETE ON audit.change_log FOR EACH ROW EXECUTE FUNCTION audit.prevent_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_dirty",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "activity_alerts",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "activity_log",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "allowed_ip_ranges",
                schema: "security");

            migrationBuilder.DropTable(
                name: "captcha_challenges",
                schema: "security");

            migrationBuilder.DropTable(
                name: "change_log",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "effective_permissions",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "external_identities",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "group_permissions",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "group_roles",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "inbox_messages",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "login_failures",
                schema: "security");

            migrationBuilder.DropTable(
                name: "login_log",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "organization_settings",
                schema: "configuration");

            migrationBuilder.DropTable(
                name: "origin_failures",
                schema: "security");

            migrationBuilder.DropTable(
                name: "otp_challenges",
                schema: "security");

            migrationBuilder.DropTable(
                name: "outbox_events",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "outbox_sequences",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "role_permissions",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "scopes",
                schema: "oauth");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "sessions");

            migrationBuilder.DropTable(
                name: "sms_messages",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "subsystem_managers",
                schema: "delegation");

            migrationBuilder.DropTable(
                name: "system_errors",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "tokens",
                schema: "oauth");

            migrationBuilder.DropTable(
                name: "user_claims",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "user_groups",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "user_permissions",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "user_roles",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "user_tokens",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "effective_access",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "authorizations",
                schema: "oauth");

            migrationBuilder.DropTable(
                name: "groups",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "activities",
                schema: "applications");

            migrationBuilder.DropTable(
                name: "roles",
                schema: "authorization");

            migrationBuilder.DropTable(
                name: "users",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "applications",
                schema: "oauth");

            migrationBuilder.DropTable(
                name: "subsystems",
                schema: "applications");
        }
    }
}
