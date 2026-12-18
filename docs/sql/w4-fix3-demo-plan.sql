-- W4-Fix3. PostgreSQL. Review and fill the three rows with independently verified values.
-- Default is ROLLBACK. A separate owner approval is required to change it to COMMIT.
BEGIN ISOLATION LEVEL SERIALIZABLE;
CREATE TEMP TABLE fix3_plan (
  application_id uuid PRIMARY KEY, owner_id uuid UNIQUE NOT NULL, property_id uuid NOT NULL,
  amount numeric NOT NULL, shares integer NOT NULL, wallet numeric NOT NULL,
  account_kind text NOT NULL CHECK (account_kind IN ('active','inactive','template')),
  confirmed_legacy_without_debit boolean NOT NULL
) ON COMMIT DROP;
INSERT INTO fix3_plan VALUES
-- Replace NULLs with verified IDs and values. Set true only with independent generator/ledger evidence.
(NULL, NULL, NULL, NULL, NULL, NULL, 'active', false),
(NULL, NULL, NULL, NULL, NULL, NULL, 'inactive', false),
(NULL, NULL, NULL, NULL, NULL, NULL, 'template', false);

-- Before values and proposed outcome. No wallet or journal amounts are changed.
SELECT p.account_kind, p.application_id, a."Status" AS status_before, 'rejected' AS status_after,
       u."WalletBalance" AS wallet_before, p.wallet AS expected_wallet_after,
       p.amount AS unbacked_amount, u."IsTemplate" AS template_before
FROM fix3_plan p LEFT JOIN "DemoInvestmentApplications" a ON a."Id" = p.application_id
LEFT JOIN "DemoUsers" u ON u."Id" = p.owner_id ORDER BY p.account_kind;

DO $$
DECLARE r record; a record; u record;
BEGIN
  IF (SELECT count(*) FROM fix3_plan) <> 3 OR
     (SELECT count(DISTINCT account_kind) FROM fix3_plan) <> 3 OR
     EXISTS (SELECT 1 FROM fix3_plan WHERE NOT confirmed_legacy_without_debit OR amount <= 0 OR shares <= 0)
  THEN RAISE EXCEPTION 'Three independently confirmed legacy cases are required'; END IF;

  FOR r IN SELECT * FROM fix3_plan ORDER BY owner_id LOOP
    SELECT * INTO STRICT u FROM "DemoUsers" WHERE "Id" = r.owner_id FOR UPDATE;
    SELECT * INTO STRICT a FROM "DemoInvestmentApplications" WHERE "Id" = r.application_id FOR UPDATE;
    IF a."DemoUserId" <> r.owner_id OR a."PropertyId" <> r.property_id OR
       a."RequestedAmount" <> r.amount OR a."RequestedShares" <> r.shares OR
       a."ApprovedAmount" IS NOT NULL OR a."ApprovedShares" IS NOT NULL OR u."WalletBalance" <> r.wallet
    THEN RAISE EXCEPTION 'Preconditions changed for %', r.application_id; END IF;
    IF (r.account_kind = 'active' AND (NOT u."IsActive" OR u."IsTemplate")) OR
       (r.account_kind = 'inactive' AND (u."IsActive" OR u."IsTemplate")) OR
       (r.account_kind = 'template' AND (u."IsActive" OR (NOT u."IsTemplate" AND NOT EXISTS (
          SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId" = r.owner_id AND "Action" = 'W4Fix3LegacyTemplateRetired'))))
    THEN RAISE EXCEPTION 'Account role changed for %', r.owner_id; END IF;

    IF a."Status" = 'rejected' AND EXISTS (
      SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId" = r.owner_id AND "Action" = 'W4Fix3LegacyReservationCancelled'
        AND "Details" LIKE '%' || r.application_id::text || '%')
    THEN CONTINUE; END IF;
    IF a."Status" NOT IN ('pending','carried') OR EXISTS (
      SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId" = r.owner_id AND "Action" = 'ApplicateForInvestment'
        AND "Details" LIKE '%' || r.application_id::text || '%') OR EXISTS (
      SELECT 1 FROM "DemoUserTransactions" WHERE "DemoUserId" = r.owner_id AND "PropertyId" = r.property_id
        AND abs("Amount") = r.amount AND "Shares" = r.shares)
    THEN RAISE EXCEPTION 'Possible debit or unexpected state for %; reconcile manually', r.application_id; END IF;
    UPDATE "DemoInvestmentApplications" SET "Status" = 'rejected' WHERE "Id" = r.application_id;
    INSERT INTO "DemoActionLogs" ("Id","DemoUserId","Action","Details","Timestamp")
      VALUES (gen_random_uuid(), r.owner_id, 'W4Fix3LegacyReservationCancelled',
        json_build_object('applicationId',r.application_id,'reason','Confirmed legacy generation without debit; no refund',
          'amount',r.amount,'walletUnchanged',r.wallet)::text, now());
  END LOOP;

  IF EXISTS (SELECT 1 FROM "DemoInvestmentApplications" app JOIN fix3_plan p ON p.owner_id = app."DemoUserId"
    WHERE p.account_kind = 'template' AND app."Status" IN ('pending','carried'))
  THEN RAISE EXCEPTION 'Template still has open applications'; END IF;
  UPDATE "DemoUsers" SET "IsTemplate" = false
    WHERE "Id" = (SELECT owner_id FROM fix3_plan WHERE account_kind = 'template') AND "IsTemplate" AND NOT "IsActive";
  IF FOUND THEN
    INSERT INTO "DemoActionLogs" ("Id","DemoUserId","Action","Details","Timestamp")
      SELECT gen_random_uuid(), owner_id, 'W4Fix3LegacyTemplateRetired',
        'Legacy template retained inactive; create a new W4-Fix3 template after owner approval.', now()
      FROM fix3_plan WHERE account_kind = 'template';
  END IF;
END $$;
SELECT p.account_kind, a."Id", a."Status", u."WalletBalance", u."IsTemplate"
FROM fix3_plan p JOIN "DemoInvestmentApplications" a ON a."Id" = p.application_id
JOIN "DemoUsers" u ON u."Id" = p.owner_id ORDER BY p.account_kind;
ROLLBACK;
