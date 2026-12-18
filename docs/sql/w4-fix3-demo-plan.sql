-- W4-Fix4. PostgreSQL. Owner approval required before any production execution.
-- This script performs changes inside a transaction, then ROLLBACK by default.
-- Never run the correction in production without separate authorization.
-- Read-only evidence: 2026-12-18, realestate_wkn3, TLS, transaction_read_only=on.
-- Legacy generator c4ed49d creates pending applications without debits and
-- retains the listed shares in the investment. IDs and values below were checked
-- against applications, wallets, offers, investments, action logs and ledger.
BEGIN ISOLATION LEVEL SERIALIZABLE;

CREATE TEMP TABLE fix3_plan (
  application_id uuid PRIMARY KEY, owner_id uuid UNIQUE NOT NULL, property_id uuid NOT NULL,
  amount numeric NOT NULL, shares integer NOT NULL, wallet numeric NOT NULL,
  account_kind text NOT NULL CHECK (account_kind IN ('active','inactive','template')),
  confirmed_legacy_without_debit boolean NOT NULL
) ON COMMIT DROP;
INSERT INTO fix3_plan VALUES
('a7e5b28c-4404-4bc0-bdaa-6757ce5350eb','82185f8d-bfbe-4b50-b6c2-b5031441e225','128fb5a2-f769-4db9-bb6e-033379502a72',3000,3,45705.12,'active',true),
('fa434bfc-e655-4ffd-b780-1ce94bf144c7','966cb584-3571-4db7-9763-b7623dab8866','128fb5a2-f769-4db9-bb6e-033379502a72',3000,3,45000,'inactive',true),
('0fb72fec-e4af-4ceb-984a-f0f553cf89cb','fdb382dd-37c6-472c-b70c-934aaacffd40','128fb5a2-f769-4db9-bb6e-033379502a72',3000,3,45000,'template',true);

CREATE TEMP TABLE fix4_listings (
  owner_id uuid PRIMARY KEY, investment_id uuid UNIQUE NOT NULL, offer_id uuid UNIQUE NOT NULL,
  property_id uuid NOT NULL, shares_before integer NOT NULL, cost_before numeric NOT NULL,
  listed_shares integer NOT NULL, locked_cost numeric NOT NULL, report_count integer NOT NULL
) ON COMMIT DROP;
INSERT INTO fix4_listings VALUES
('82185f8d-bfbe-4b50-b6c2-b5031441e225','c96ccbaa-7ff7-481f-9112-f4ce74e5ca00','a5704840-0d12-433f-957c-4134d2ea79e5','f4c5cc42-2379-4c47-a364-f723793eb82a',10,10000,2,2000,5),
('966cb584-3571-4db7-9763-b7623dab8866','158813db-d29a-4bae-98d7-12dc533fc398','a37e2bd7-41ca-49c1-a146-abb390bba69e','f4c5cc42-2379-4c47-a364-f723793eb82a',10,10000,2,2000,4),
('fdb382dd-37c6-472c-b70c-934aaacffd40','bfff06bc-0e78-431c-8591-c2e97875f9b8','26f2c59e-5a8b-47da-aa95-8642fabc04e4','f4c5cc42-2379-4c47-a364-f723793eb82a',10,10000,2,2000,4);

SELECT p.account_kind, p.application_id, p.wallet AS unchanged_wallet,
       l.investment_id, l.shares_before, l.cost_before, l.offer_id, l.listed_shares,
       l.locked_cost, CASE WHEN p.account_kind='template' THEN 'deactivate offer and archive template'
         ELSE 'correct portfolio shares and cost' END AS proposed_action, l.report_count
FROM fix3_plan p JOIN fix4_listings l USING (owner_id) ORDER BY p.account_kind;

DO $$
DECLARE r record; u record; a record; l record; i record; o record; done boolean;
BEGIN
  IF (SELECT count(*) FROM fix3_plan) <> 3 OR
     (SELECT count(DISTINCT account_kind) FROM fix3_plan) <> 3 OR
     (SELECT count(*) FROM fix4_listings JOIN fix3_plan USING (owner_id)) <> 3 OR
     EXISTS (SELECT 1 FROM fix3_plan WHERE NOT confirmed_legacy_without_debit OR amount <= 0 OR shares <= 0)
  THEN RAISE EXCEPTION 'Three independently confirmed cases are required'; END IF;

  FOR r IN SELECT * FROM fix3_plan ORDER BY owner_id LOOP
    SELECT * INTO STRICT u FROM "DemoUsers" WHERE "Id"=r.owner_id FOR UPDATE;
    SELECT * INTO STRICT a FROM "DemoInvestmentApplications" WHERE "Id"=r.application_id FOR UPDATE;
    SELECT * INTO STRICT l FROM fix4_listings WHERE owner_id=r.owner_id;
    SELECT * INTO STRICT i FROM "DemoInvestments" WHERE "Id"=l.investment_id FOR UPDATE;
    SELECT * INTO STRICT o FROM "DemoShareOffers" WHERE "Id"=l.offer_id FOR UPDATE;
    IF a."DemoUserId" IS DISTINCT FROM r.owner_id OR a."PropertyId" IS DISTINCT FROM r.property_id OR
       a."RequestedAmount" IS DISTINCT FROM r.amount OR a."RequestedShares" IS DISTINCT FROM r.shares OR
       a."ApprovedAmount" IS NOT NULL OR a."ApprovedShares" IS NOT NULL OR u."WalletBalance" IS DISTINCT FROM r.wallet OR
       (SELECT count(*) FROM "DemoMonthlyReports" WHERE "DemoUserId"=r.owner_id) <> l.report_count
    THEN RAISE EXCEPTION 'Application, wallet or report preconditions changed for %', r.owner_id; END IF;
    IF i."DemoUserId" IS DISTINCT FROM r.owner_id OR i."PropertyId" IS DISTINCT FROM l.property_id OR
       o."DemoSellerId" IS DISTINCT FROM r.owner_id OR o."PropertyId" IS DISTINCT FROM l.property_id OR
       o."DemoInvestmentId" IS DISTINCT FROM l.investment_id OR o."SharesForSale" IS DISTINCT FROM l.listed_shares OR
       o."LockedInvestedAmount" IS DISTINCT FROM l.locked_cost OR l.shares_before <= l.listed_shares OR
       round(l.cost_before*l.listed_shares/l.shares_before,2) <> l.locked_cost
    THEN RAISE EXCEPTION 'Listing ownership or cost changed for %', r.owner_id; END IF;
    done := a."Status"='rejected' AND EXISTS (
      SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId"=r.owner_id AND "Action"='W4Fix4LegacyReservationCancelled'
        AND "Details" LIKE '%'||r.application_id::text||'%');
    IF (r.account_kind='active' AND (NOT u."IsActive" OR u."IsTemplate")) OR
       (r.account_kind='inactive' AND (u."IsActive" OR u."IsTemplate")) OR
       (r.account_kind='template' AND (u."IsActive" OR
         (NOT u."IsTemplate" AND NOT (done AND EXISTS (SELECT 1 FROM "DemoActionLogs"
           WHERE "DemoUserId"=r.owner_id AND "Action"='W4Fix4LegacyTemplateRetired')))))
    THEN RAISE EXCEPTION 'Account role changed for %', r.owner_id; END IF;

    IF done THEN
      IF r.account_kind='template' THEN
        IF o."IsActive" OR i."Shares" <> l.shares_before OR i."InvestedAmount" <> l.cost_before OR u."IsTemplate"
        THEN RAISE EXCEPTION 'Archived template changed for %', r.owner_id; END IF;
      ELSE
        IF NOT o."IsActive" OR i."Shares" <> l.shares_before-l.listed_shares OR
           i."InvestedAmount" <> l.cost_before-l.locked_cost OR NOT EXISTS (
             SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId"=r.owner_id AND "Action"='W4Fix4LegacyListingCorrected'
               AND "Details" LIKE '%'||l.offer_id::text||'%')
        THEN RAISE EXCEPTION 'Corrected position changed for %', r.owner_id; END IF;
      END IF;
      CONTINUE;
    END IF;

    -- The legacy investment debit records the full 10 shares once.
    -- Type 0 is Investment in the persisted TransactionType enum.
    IF (SELECT count(*) FROM "DemoUserTransactions" WHERE "DemoUserId"=r.owner_id
          AND "PropertyId"=l.property_id AND "Type"=0 AND "Amount"=-l.cost_before
          AND "Shares"=l.shares_before) <> 1 OR
       a."Status" NOT IN ('pending','carried') OR NOT o."IsActive" OR
       i."Shares" <> l.shares_before OR i."InvestedAmount" <> l.cost_before OR EXISTS (
         SELECT 1 FROM "DemoActionLogs" WHERE "DemoUserId"=r.owner_id AND "Action"='ApplicateForInvestment'
           AND "Details" LIKE '%'||r.application_id::text||'%') OR EXISTS (
         SELECT 1 FROM "DemoUserTransactions" WHERE "DemoUserId"=r.owner_id AND "PropertyId"=r.property_id
           AND abs("Amount")=r.amount AND "Shares"=r.shares) OR EXISTS (
         SELECT 1 FROM "DemoShareOffers" WHERE "DemoInvestmentId"=l.investment_id AND "IsActive" AND "Id"<>l.offer_id) OR EXISTS (
         SELECT 1 FROM "DemoShareTransactions" WHERE "DemoSellerId"=r.owner_id AND "PropertyId"=l.property_id)
    THEN RAISE EXCEPTION 'Possible debit, trade or changed position for %; reconcile manually', r.owner_id; END IF;

    UPDATE "DemoInvestmentApplications" SET "Status"='rejected' WHERE "Id"=r.application_id;
    INSERT INTO "DemoActionLogs" ("Id","DemoUserId","Action","Details","Timestamp")
      VALUES (gen_random_uuid(),r.owner_id,'W4Fix4LegacyReservationCancelled',
        json_build_object('applicationId',r.application_id,'reason','Legacy generation without debit; no refund',
          'amount',r.amount,'walletUnchanged',r.wallet)::text,now());
    IF r.account_kind='template' THEN
      IF EXISTS (SELECT 1 FROM "DemoInvestmentApplications" WHERE "DemoUserId"=r.owner_id AND "Status" IN ('pending','carried'))
      THEN RAISE EXCEPTION 'Template still has open applications'; END IF;
      UPDATE "DemoShareOffers" SET "IsActive"=false WHERE "Id"=l.offer_id;
      UPDATE "DemoUsers" SET "IsTemplate"=false WHERE "Id"=r.owner_id AND NOT "IsActive";
      INSERT INTO "DemoActionLogs" ("Id","DemoUserId","Action","Details","Timestamp")
        VALUES (gen_random_uuid(),r.owner_id,'W4Fix4LegacyTemplateRetired',
          json_build_object('offerId',l.offer_id,'reason','Legacy template archived')::text,now());
    ELSE
      UPDATE "DemoInvestments" SET "Shares"=l.shares_before-l.listed_shares,
        "InvestedAmount"=l.cost_before-l.locked_cost WHERE "Id"=l.investment_id;
      INSERT INTO "DemoActionLogs" ("Id","DemoUserId","Action","Details","Timestamp")
        VALUES (gen_random_uuid(),r.owner_id,'W4Fix4LegacyListingCorrected',
          json_build_object('investmentId',l.investment_id,'offerId',l.offer_id,
            'sharesRemoved',l.listed_shares,'costRemoved',l.locked_cost)::text,now());
    END IF;
  END LOOP;
END $$;

SELECT p.account_kind,a."Status",u."WalletBalance",u."IsTemplate",i."Shares",i."InvestedAmount",
       o."IsActive",o."SharesForSale",o."LockedInvestedAmount",
       (SELECT count(*) FROM "DemoMonthlyReports" m WHERE m."DemoUserId"=p.owner_id) AS reports
FROM fix3_plan p JOIN fix4_listings l USING (owner_id)
JOIN "DemoInvestmentApplications" a ON a."Id"=p.application_id
JOIN "DemoUsers" u ON u."Id"=p.owner_id
JOIN "DemoInvestments" i ON i."Id"=l.investment_id
JOIN "DemoShareOffers" o ON o."Id"=l.offer_id ORDER BY p.account_kind;
ROLLBACK;
