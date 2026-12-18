-- Reprise d'une base CertSight créée par une bêta (v0.8.0-beta à v0.9.2-beta).
-- La v1 regroupe les migrations EF Core en une migration unique. Ce script remplace
-- l'historique uniquement si toutes les migrations de la v0.9.2-beta sont appliquées
-- et si le schéma correspond exactement à la migration unique ; sinon, rien n'est modifié.
-- Usage : docs/deployment.md §5. Le script peut être relancé sans effet.
DO $upgrade$
DECLARE
    initial_schema constant text := '20261218140834_InitialSchema';
    beta_migrations constant text[] := ARRAY[
        '20261116201849_InitialCreate',
        '20261116203619_AddTenantEntities',
        '20261116215816_SeedIdentityRoles',
        '20261117205253_AddUserStatus',
        '20261123115818_AddMonitoringSnapshots',
        '20261123122319_AddMonitoringSettingsAndRegistration',
        '20261123130108_AddWorkerHeartbeat',
        '20261123144608_AddAlerts',
        '20261123173719_WorkerControlAndUserAudit',
        '20261123233524_AddServerSettings',
        '20261124192212_AddDomainMonitors',
        '20261124192736_AddNotificationRecipients',
        '20261124194226_AddSmtpSettings',
        '20261124194455_AddNotificationOutbox',
        '20261124213136_AddOrganizationProfilesAndFeatureOptions',
        '20261128125128_ImproveSmtpDelivery'];
    expected_fingerprint constant text := '1949fe6cde5f2569708d482d0215de35';
    applied text[];
    fingerprint text;
BEGIN
    IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
        RAISE EXCEPTION 'Aucun historique de migrations CertSight dans cette base.';
    END IF;

    LOCK TABLE "__EFMigrationsHistory" IN ACCESS EXCLUSIVE MODE;
    SELECT coalesce(array_agg("MigrationId" ORDER BY "MigrationId"), ARRAY[]::text[])
    INTO applied
    FROM "__EFMigrationsHistory";

    IF applied = ARRAY[initial_schema] THEN
        RAISE NOTICE 'La base utilise déjà la migration unique : aucune modification.';
        RETURN;
    END IF;

    IF applied IS DISTINCT FROM beta_migrations THEN
        RAISE EXCEPTION 'Historique de migrations inattendu : appliquez d''abord toutes les migrations de la v0.9.2-beta, puis relancez ce script.';
    END IF;

    -- Valeurs par défaut laissées par d'anciens ajouts de colonnes ; la migration unique ne les crée pas.
    ALTER TABLE "AspNetUsers" ALTER COLUMN "MustChangePassword" DROP DEFAULT;
    ALTER TABLE "Organizations" ALTER COLUMN "NotificationRecipients" DROP DEFAULT;
    ALTER TABLE "WorkerHeartbeats"
        ALTER COLUMN "BeatIntervalSeconds" DROP DEFAULT,
        ALTER COLUMN "IsBusy" DROP DEFAULT,
        ALTER COLUMN "LastCycleDurationMs" DROP DEFAULT,
        ALTER COLUMN "LastPruneDeleted" DROP DEFAULT,
        ALTER COLUMN "LastSeenAt" DROP DEFAULT,
        ALTER COLUMN "PollIntervalSeconds" DROP DEFAULT,
        ALTER COLUMN "StartedAt" DROP DEFAULT;

    SELECT md5(string_agg(item, E'\n' ORDER BY item COLLATE "C"))
    INTO fingerprint
    FROM (
        SELECT format('column %s.%s %s %s %s %s', c.table_name, c.column_name, c.udt_name,
            coalesce(c.character_maximum_length::text, ''), c.is_nullable, coalesce(c.column_default, '')) AS item
        FROM information_schema.columns c
        WHERE c.table_schema = 'public' AND c.table_name <> '__EFMigrationsHistory'
        UNION ALL
        SELECT format('index %s', i.indexdef)
        FROM pg_indexes i
        WHERE i.schemaname = 'public' AND i.tablename <> '__EFMigrationsHistory'
        UNION ALL
        SELECT format('constraint %s %s %s', con.conrelid::regclass, con.conname, pg_get_constraintdef(con.oid))
        FROM pg_constraint con
        JOIN pg_namespace n ON n.oid = con.connamespace
        WHERE n.nspname = 'public' AND con.conrelid <> '"__EFMigrationsHistory"'::regclass
        UNION ALL
        SELECT format('role %s %s %s', "Id", "Name", "NormalizedName") FROM "AspNetRoles"
    ) AS schema_items;

    IF fingerprint IS DISTINCT FROM expected_fingerprint THEN
        RAISE EXCEPTION 'Le schéma de la base ne correspond pas à la v0.9.2-beta : aucune modification appliquée.';
    END IF;

    DELETE FROM "__EFMigrationsHistory";
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES (initial_schema, '10.0.16');
    RAISE NOTICE 'Historique remplacé par la migration unique %.', initial_schema;
END
$upgrade$;
