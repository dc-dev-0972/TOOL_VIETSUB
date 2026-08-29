/*
    SUBVID - Commercial plan catalog, model allowlists and cost rates V12
    Target: Microsoft SQL Server 2019+

    Deploy V1 through V11 first. This migration is transactional and idempotent.
    It preserves the existing FREE/PRO plan identifiers and subscription links.
*/

USE [TOOL_VIETSUB];
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.schema_versions', N'U') IS NULL
    OR OBJECT_ID(N'dbo.service_plans', N'U') IS NULL
    OR OBJECT_ID(N'dbo.service_plan_cloud_policies', N'U') IS NULL
    OR OBJECT_ID(N'dbo.cloud_key_pool_plans', N'U') IS NULL
    OR OBJECT_ID(N'dbo.purchase_orders', N'U') IS NULL
    OR OBJECT_ID(N'dbo.purchase_payment_transactions', N'U') IS NULL
    OR OBJECT_ID(N'dbo.financial_cost_rates', N'U') IS NULL
    OR OBJECT_ID(N'dbo.cloud_usage_ledger', N'U') IS NULL
    OR OBJECT_ID(N'dbo.usage_records', N'U') IS NULL
BEGIN
    THROW 51000, 'Deploy TOOL_VIETSUB schemas V1 through V11 before pricing catalog V12.', 1;
END;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.schema_versions
    WHERE version_no = 12
      AND version_name <> N'Commercial plans, model allowlists and API cost rates'
)
BEGIN
    THROW 51000, 'Schema version 12 is already used by another migration.', 1;
END;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @now_utc DATETIME2(3) = SYSUTCDATETIME();
    DECLARE @admin_id UNIQUEIDENTIFIER =
    (
        SELECT TOP (1) user_id
        FROM dbo.users
        WHERE role_code = 'ADMIN'
          AND status_code = 'ACTIVE'
          AND deleted_at_utc IS NULL
        ORDER BY created_at_utc, user_id
    );

    IF @admin_id IS NULL
    BEGIN
        THROW 51000, 'An active administrator is required to own V12 finance rates and audit records.', 1;
    END;

    DECLARE @before_state NVARCHAR(MAX) =
    (
        SELECT
            JSON_QUERY
            ((
                SELECT plan_id, plan_code, display_name, description,
                    monthly_quota_minutes, max_video_minutes, features_json,
                    price_amount, currency_code, billing_period_days,
                    is_public, is_active
                FROM dbo.service_plans
                ORDER BY plan_code
                FOR JSON PATH
            )) AS plans,
            JSON_QUERY
            ((
                SELECT service_plan.plan_code, policy.provider_code, policy.allocation_mode,
                    policy.monthly_token_limit, policy.allowed_models_json,
                    policy.allow_shared_fallback, policy.is_active
                FROM dbo.service_plan_cloud_policies policy
                JOIN dbo.service_plans service_plan ON service_plan.plan_id = policy.plan_id
                ORDER BY service_plan.plan_code, policy.provider_code
                FOR JSON PATH
            )) AS cloudPolicies,
            JSON_QUERY
            ((
                SELECT purchase.order_id, purchase.order_number, purchase.status_code,
                    purchase.plan_code_snapshot, purchase.price_amount,
                    purchase.created_at_utc
                FROM dbo.purchase_orders purchase
                WHERE purchase.status_code = 'PENDING'
                ORDER BY purchase.created_at_utc
                FOR JSON PATH
            )) AS pendingOrders
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
    );

    DECLARE @plan_seed TABLE
    (
        plan_code             VARCHAR(30)    NOT NULL PRIMARY KEY,
        display_name          NVARCHAR(100)  NOT NULL,
        description           NVARCHAR(500)  NOT NULL,
        monthly_quota_minutes DECIMAL(12,2)  NOT NULL,
        max_video_minutes     DECIMAL(12,2)  NOT NULL,
        features_json         NVARCHAR(MAX)  NOT NULL,
        price_amount          DECIMAL(18,2)  NOT NULL,
        monthly_token_limit   DECIMAL(20,0)  NOT NULL
    );

    INSERT INTO @plan_seed
    (
        plan_code, display_name, description, monthly_quota_minutes,
        max_video_minutes, features_json, price_amount, monthly_token_limit
    )
    VALUES
        ('FREE', N'Miễn phí',
            N'Gói khởi đầu để trải nghiệm xử lý video ngắn và dịch Cloud tiết kiệm.',
            60, 20,
            N'["subtitle.transcribe","subtitle.translate","video.export"]',
            0, 100000),
        ('STARTER', N'Khởi đầu',
            N'Gói trả phí tiết kiệm cho người dùng cá nhân và video ngắn.',
            300, 30,
            N'["subtitle.transcribe","subtitle.translate","voice.generate","ocr.detect","video.export"]',
            79000, 500000),
        ('PRO', N'Chuyên nghiệp',
            N'Đầy đủ công cụ dịch, tạo giọng, OCR và xuất video với model tiêu chuẩn.',
            1200, 120,
            N'["subtitle.transcribe","subtitle.translate","voice.generate","ocr.detect","video.export"]',
            299000, 2000000),
        ('BUSINESS', N'Doanh nghiệp',
            N'Hạn mức lớn cho nhóm sản xuất nội dung sử dụng model tiêu chuẩn.',
            3000, 240,
            N'["subtitle.transcribe","subtitle.translate","voice.generate","ocr.detect","video.export"]',
            699000, 5000000),
        ('STUDIO', N'Studio',
            N'Gói chất lượng cao với quyền sử dụng các model dịch mạnh nhất.',
            1200, 120,
            N'["subtitle.transcribe","subtitle.translate","voice.generate","ocr.detect","video.export"]',
            899000, 2000000);

    IF EXISTS (SELECT 1 FROM @plan_seed WHERE ISJSON(features_json) <> 1)
    BEGIN
        THROW 51000, 'V12 contains an invalid feature list.', 1;
    END;

    UPDATE service_plan
    SET display_name = seed.display_name,
        description = seed.description,
        monthly_quota_minutes = seed.monthly_quota_minutes,
        max_video_minutes = seed.max_video_minutes,
        features_json = seed.features_json,
        price_amount = seed.price_amount,
        currency_code = 'VND',
        billing_period_days = 30,
        is_public = 1,
        is_active = 1,
        updated_at_utc = @now_utc
    FROM dbo.service_plans service_plan
    JOIN @plan_seed seed ON seed.plan_code = service_plan.plan_code;

    INSERT INTO dbo.service_plans
    (
        plan_id, plan_code, display_name, description,
        monthly_quota_minutes, max_video_minutes, features_json,
        price_amount, currency_code, billing_period_days,
        is_public, is_active, created_at_utc, updated_at_utc
    )
    SELECT NEWID(), seed.plan_code, seed.display_name, seed.description,
        seed.monthly_quota_minutes, seed.max_video_minutes, seed.features_json,
        seed.price_amount, 'VND', 30, 1, 1, @now_utc, @now_utc
    FROM @plan_seed seed
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.service_plans existing
        WHERE existing.plan_code = seed.plan_code
    );

    /* Paid plans share the existing paid/legacy key pools. Policies still decide
       which providers and models each plan is allowed to use. */
    INSERT INTO dbo.cloud_key_pool_plans (pool_id, plan_id, created_at_utc)
    SELECT DISTINCT source_link.pool_id, target_plan.plan_id, @now_utc
    FROM dbo.service_plans source_plan
    JOIN dbo.cloud_key_pool_plans source_link ON source_link.plan_id = source_plan.plan_id
    CROSS JOIN dbo.service_plans target_plan
    WHERE source_plan.plan_code = 'PRO'
      AND target_plan.plan_code IN ('STARTER', 'BUSINESS', 'STUDIO')
      AND NOT EXISTS
      (
          SELECT 1
          FROM dbo.cloud_key_pool_plans existing
          WHERE existing.pool_id = source_link.pool_id
            AND existing.plan_id = target_plan.plan_id
      );

    DECLARE @policy_seed TABLE
    (
        plan_code             VARCHAR(30)    NOT NULL,
        provider_code         VARCHAR(30)    NOT NULL,
        monthly_token_limit   DECIMAL(20,0)  NOT NULL,
        allowed_models_json   NVARCHAR(MAX)  NOT NULL,
        is_active             BIT            NOT NULL,
        PRIMARY KEY (plan_code, provider_code)
    );

    INSERT INTO @policy_seed
        (plan_code, provider_code, monthly_token_limit, allowed_models_json, is_active)
    VALUES
        ('FREE', 'openai', 100000, N'["gpt-5.6-luna"]', 0),
        ('FREE', 'gemini', 100000, N'["gemini-3.6-flash"]', 0),
        ('FREE', 'deepseek', 100000, N'["deepseek-v4-flash"]', 0),
        ('FREE', 'groq', 100000, N'["openai/gpt-oss-20b"]', 1),

        ('STARTER', 'openai', 500000, N'["gpt-5.6-luna"]', 1),
        ('STARTER', 'gemini', 500000, N'["gemini-3.6-flash"]', 0),
        ('STARTER', 'deepseek', 500000, N'["deepseek-v4-flash"]', 1),
        ('STARTER', 'groq', 500000, N'["openai/gpt-oss-20b","openai/gpt-oss-120b"]', 1),

        ('PRO', 'openai', 2000000, N'["gpt-5.6-luna"]', 1),
        ('PRO', 'gemini', 2000000, N'["gemini-3.6-flash"]', 1),
        ('PRO', 'deepseek', 2000000, N'["deepseek-v4-flash","deepseek-v4-pro"]', 1),
        ('PRO', 'groq', 2000000, N'["openai/gpt-oss-20b","openai/gpt-oss-120b"]', 1),

        ('BUSINESS', 'openai', 5000000, N'["gpt-5.6-luna"]', 1),
        ('BUSINESS', 'gemini', 5000000, N'["gemini-3.6-flash"]', 1),
        ('BUSINESS', 'deepseek', 5000000, N'["deepseek-v4-flash","deepseek-v4-pro"]', 1),
        ('BUSINESS', 'groq', 5000000, N'["openai/gpt-oss-20b","openai/gpt-oss-120b"]', 1),

        ('STUDIO', 'openai', 2000000, N'["gpt-5.6-luna","gpt-5.6-terra","gpt-5.6-sol"]', 1),
        ('STUDIO', 'gemini', 2000000, N'["gemini-3.6-flash","gemini-3.1-pro-preview"]', 1),
        ('STUDIO', 'deepseek', 2000000, N'["deepseek-v4-flash","deepseek-v4-pro"]', 1),
        ('STUDIO', 'groq', 2000000, N'["openai/gpt-oss-20b","openai/gpt-oss-120b"]', 1);

    IF EXISTS
    (
        SELECT 1
        FROM @policy_seed
        WHERE ISJSON(allowed_models_json) <> 1
           OR allowed_models_json LIKE N'%"*"%'
    )
    BEGIN
        THROW 51000, 'V12 contains an invalid or wildcard model allowlist.', 1;
    END;

    UPDATE policy
    SET allocation_mode = 'SHARED',
        monthly_token_limit = seed.monthly_token_limit,
        allowed_models_json = seed.allowed_models_json,
        allow_shared_fallback = 0,
        is_active = seed.is_active,
        updated_at_utc = @now_utc
    FROM dbo.service_plan_cloud_policies policy
    JOIN dbo.service_plans service_plan ON service_plan.plan_id = policy.plan_id
    JOIN @policy_seed seed
      ON seed.plan_code = service_plan.plan_code
     AND seed.provider_code = policy.provider_code;

    INSERT INTO dbo.service_plan_cloud_policies
    (
        plan_id, provider_code, allocation_mode, monthly_token_limit,
        allowed_models_json, allow_shared_fallback, is_active,
        created_at_utc, updated_at_utc
    )
    SELECT service_plan.plan_id, seed.provider_code, 'SHARED', seed.monthly_token_limit,
        seed.allowed_models_json, 0, seed.is_active, @now_utc, @now_utc
    FROM @policy_seed seed
    JOIN dbo.service_plans service_plan ON service_plan.plan_code = seed.plan_code
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM dbo.service_plan_cloud_policies existing
        WHERE existing.plan_id = service_plan.plan_id
          AND existing.provider_code = seed.provider_code
    );

    DECLARE @rate_seed TABLE
    (
        rate_type_code                VARCHAR(20)    NOT NULL,
        display_name                  NVARCHAR(120)  NOT NULL,
        provider_code                 VARCHAR(30)    NOT NULL,
        model_id                      NVARCHAR(160)  NULL,
        operation_code                VARCHAR(40)    NULL,
        unit_code                     VARCHAR(30)    NOT NULL,
        input_cost_per_million        DECIMAL(19,8)  NOT NULL,
        output_cost_per_million       DECIMAL(19,8)  NOT NULL,
        cached_input_cost_per_million DECIMAL(19,8)  NOT NULL,
        request_unit_cost             DECIMAL(19,8)  NOT NULL,
        flat_unit_cost                DECIMAL(19,8)  NOT NULL,
        currency_code                 CHAR(3)        NOT NULL,
        exchange_rate_to_vnd          DECIMAL(19,8)  NOT NULL,
        effective_from_utc            DATETIME2(3)   NOT NULL,
        effective_to_utc              DATETIME2(3)   NULL
    );

    /* Cloud token prices are USD per one million tokens. DeepSeek uses peak
       rates so Finance never understates the direct provider cost. */
    INSERT INTO @rate_seed
    (
        rate_type_code, display_name, provider_code, model_id,
        operation_code, unit_code, input_cost_per_million,
        output_cost_per_million, cached_input_cost_per_million,
        request_unit_cost, flat_unit_cost, currency_code,
        exchange_rate_to_vnd, effective_from_utc, effective_to_utc
    )
    VALUES
        ('CLOUD_TOKEN', N'OpenAI GPT-5.6 Luna', 'OPENAI', N'gpt-5.6-luna',
            'TRANSLATION', 'LLM_TOKEN', 0.20, 1.20, 0.02, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'OpenAI GPT-5.6 Terra', 'OPENAI', N'gpt-5.6-terra',
            'TRANSLATION', 'LLM_TOKEN', 2.00, 12.00, 0.20, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'OpenAI GPT-5.6 Sol', 'OPENAI', N'gpt-5.6-sol',
            'TRANSLATION', 'LLM_TOKEN', 4.00, 20.00, 0.40, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'Gemini 3.6 Flash · 2026', 'GEMINI', N'gemini-3.6-flash',
            'TRANSLATION', 'LLM_TOKEN', 0.75, 3.75, 0.075, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', '2027-01-01T00:00:00'),
        ('CLOUD_TOKEN', N'Gemini 3.6 Flash · 2027', 'GEMINI', N'gemini-3.6-flash',
            'TRANSLATION', 'LLM_TOKEN', 1.50, 7.50, 0.15, 0, 0, 'USD', 27000,
            '2027-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'Gemini 3.1 Pro Preview', 'GEMINI', N'gemini-3.1-pro-preview',
            'TRANSLATION', 'LLM_TOKEN', 2.00, 12.00, 0.20, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'DeepSeek V4 Flash · peak', 'DEEPSEEK', N'deepseek-v4-flash',
            'TRANSLATION', 'LLM_TOKEN', 0.44, 1.32, 0.014, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'DeepSeek V4 Pro · peak', 'DEEPSEEK', N'deepseek-v4-pro',
            'TRANSLATION', 'LLM_TOKEN', 1.32, 3.96, 0.044, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'Groq GPT-OSS 20B', 'GROQ', N'openai/gpt-oss-20b',
            'TRANSLATION', 'LLM_TOKEN', 0.075, 0.30, 0.037, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('CLOUD_TOKEN', N'Groq GPT-OSS 120B', 'GROQ', N'openai/gpt-oss-120b',
            'TRANSLATION', 'LLM_TOKEN', 0.15, 0.60, 0.075, 0, 0, 'USD', 27000,
            '2026-01-01T00:00:00', NULL),
        ('USAGE_UNIT', N'Xử lý media trên máy người dùng', 'DESKTOP_APP', NULL,
            'MEDIA_PROCESSING', 'MINUTE', 0, 0, 0, 0, 0, 'VND', 1,
            '2026-01-01T00:00:00', NULL);

    UPDATE rate
    SET display_name = seed.display_name,
        input_cost_per_million = seed.input_cost_per_million,
        output_cost_per_million = seed.output_cost_per_million,
        cached_input_cost_per_million = seed.cached_input_cost_per_million,
        request_unit_cost = seed.request_unit_cost,
        flat_unit_cost = seed.flat_unit_cost,
        currency_code = seed.currency_code,
        exchange_rate_to_vnd = seed.exchange_rate_to_vnd,
        effective_to_utc = seed.effective_to_utc,
        is_active = 1,
        updated_at_utc = @now_utc
    FROM dbo.financial_cost_rates rate
    JOIN @rate_seed seed
      ON seed.rate_type_code = rate.rate_type_code
     AND seed.provider_code = rate.provider_code
     AND ISNULL(seed.model_id, N'') = ISNULL(rate.model_id, N'')
     AND ISNULL(seed.operation_code, '') = ISNULL(rate.operation_code, '')
     AND seed.unit_code = rate.unit_code
     AND seed.effective_from_utc = rate.effective_from_utc;

    INSERT INTO dbo.financial_cost_rates
    (
        cost_rate_id, rate_type_code, display_name, provider_code,
        model_id, operation_code, unit_code, input_cost_per_million,
        output_cost_per_million, cached_input_cost_per_million,
        request_unit_cost, flat_unit_cost, currency_code,
        exchange_rate_to_vnd, effective_from_utc, effective_to_utc,
        is_active, created_by_admin_id, created_at_utc, updated_at_utc
    )
    SELECT NEWID(), seed.rate_type_code, seed.display_name, seed.provider_code,
        seed.model_id, seed.operation_code, seed.unit_code,
        seed.input_cost_per_million, seed.output_cost_per_million,
        seed.cached_input_cost_per_million, seed.request_unit_cost,
        seed.flat_unit_cost, seed.currency_code, seed.exchange_rate_to_vnd,
        seed.effective_from_utc, seed.effective_to_utc, 1,
        @admin_id, @now_utc, @now_utc
    FROM @rate_seed seed
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM dbo.financial_cost_rates existing
        WHERE existing.rate_type_code = seed.rate_type_code
          AND existing.provider_code = seed.provider_code
          AND ISNULL(existing.model_id, N'') = ISNULL(seed.model_id, N'')
          AND ISNULL(existing.operation_code, '') = ISNULL(seed.operation_code, '')
          AND existing.unit_code = seed.unit_code
          AND existing.effective_from_utc = seed.effective_from_utc
    );

    /* Old checkout snapshots remain payable after their UI expiry. Cancel only
       pending orders whose stored commercial price no longer matches V12. */
    DECLARE @cancelled_orders TABLE (order_id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY);
    INSERT INTO @cancelled_orders (order_id)
    SELECT purchase.order_id
    FROM dbo.purchase_orders purchase
    JOIN @plan_seed seed ON seed.plan_code = purchase.plan_code_snapshot
    WHERE purchase.status_code = 'PENDING'
      AND purchase.price_amount <> seed.price_amount;

    UPDATE payment
    SET status_code = 'CANCELLED',
        updated_at_utc = @now_utc
    FROM dbo.purchase_payment_transactions payment
    JOIN @cancelled_orders cancelled ON cancelled.order_id = payment.order_id
    WHERE payment.status_code IN ('PENDING', 'PROCESSING', 'EXPIRED');

    UPDATE purchase
    SET status_code = 'CANCELLED',
        updated_at_utc = @now_utc
    FROM dbo.purchase_orders purchase
    JOIN @cancelled_orders cancelled ON cancelled.order_id = purchase.order_id;

    /* Backfill immutable Cloud cost snapshots using the same formula as
       FinancialCostService. */
    UPDATE ledger
    SET plan_id = subscription.plan_id,
        subscription_id = subscription.subscription_id,
        cost_rate_id = rate.cost_rate_id,
        cost_amount = CAST(ROUND(calculated.raw_cost, 6) AS DECIMAL(19,6)),
        cost_currency_code = rate.currency_code,
        exchange_rate_to_vnd = rate.exchange_rate_to_vnd,
        cost_amount_vnd = CAST(ROUND(calculated.raw_cost * rate.exchange_rate_to_vnd, 2) AS DECIMAL(19,2)),
        cost_status_code = 'PRICED'
    FROM dbo.cloud_usage_ledger ledger
    CROSS APPLY
    (
        SELECT TOP (1) candidate.*
        FROM dbo.financial_cost_rates candidate
        WHERE candidate.rate_type_code = 'CLOUD_TOKEN'
          AND candidate.provider_code = UPPER(LTRIM(RTRIM(ledger.provider_code)))
          AND candidate.unit_code = UPPER(LTRIM(RTRIM(ledger.unit_code)))
          AND (candidate.model_id IS NULL OR candidate.model_id = ledger.model_id)
          AND (candidate.operation_code IS NULL OR candidate.operation_code = UPPER(LTRIM(RTRIM(ledger.operation_code))))
          AND candidate.effective_from_utc <= ledger.occurred_at_utc
          AND (candidate.effective_to_utc IS NULL OR candidate.effective_to_utc > ledger.occurred_at_utc)
        ORDER BY
            CASE WHEN candidate.model_id = ledger.model_id THEN 1 ELSE 0 END DESC,
            CASE WHEN candidate.operation_code = UPPER(LTRIM(RTRIM(ledger.operation_code))) THEN 1 ELSE 0 END DESC,
            candidate.effective_from_utc DESC
    ) rate
    OUTER APPLY
    (
        SELECT TOP (1) subscription.plan_id, subscription.subscription_id
        FROM dbo.user_subscriptions subscription
        WHERE subscription.user_id = ledger.user_id
          AND subscription.starts_at_utc <= ledger.occurred_at_utc
          AND (subscription.ends_at_utc IS NULL OR subscription.ends_at_utc > ledger.occurred_at_utc)
        ORDER BY subscription.starts_at_utc DESC
    ) subscription
    CROSS APPLY
    (
        SELECT
            CASE
                WHEN ledger.cached_input_units < 0 THEN CAST(0 AS DECIMAL(20,0))
                WHEN ledger.cached_input_units > ledger.input_units THEN ledger.input_units
                ELSE ledger.cached_input_units
            END AS cached_input
    ) usage_units
    CROSS APPLY
    (
        SELECT
            (CASE WHEN ledger.input_units - usage_units.cached_input > 0
                THEN ledger.input_units - usage_units.cached_input ELSE 0 END)
                    * rate.input_cost_per_million / 1000000.0
            + usage_units.cached_input * rate.cached_input_cost_per_million / 1000000.0
            + (CASE WHEN ledger.output_units > 0 THEN ledger.output_units ELSE 0 END)
                    * rate.output_cost_per_million / 1000000.0
            + (CASE WHEN ledger.api_request_count + ledger.retry_request_count > 0
                THEN ledger.api_request_count + ledger.retry_request_count ELSE 0 END)
                    * rate.request_unit_cost AS raw_cost
    ) calculated
    WHERE ledger.cost_status_code = 'UNPRICED';

    UPDATE usage
    SET plan_id = subscription.plan_id,
        subscription_id = subscription.subscription_id,
        cost_rate_id = rate.cost_rate_id,
        unit_cost = rate.flat_unit_cost,
        total_cost = CAST(ROUND(calculated.raw_cost, 6) AS DECIMAL(19,6)),
        currency_code = rate.currency_code,
        exchange_rate_to_vnd = rate.exchange_rate_to_vnd,
        total_cost_vnd = CAST(ROUND(calculated.raw_cost * rate.exchange_rate_to_vnd, 2) AS DECIMAL(19,2)),
        cost_status_code = 'PRICED'
    FROM dbo.usage_records usage
    CROSS APPLY
    (
        SELECT TOP (1) candidate.*
        FROM dbo.financial_cost_rates candidate
        WHERE candidate.rate_type_code = 'USAGE_UNIT'
          AND candidate.provider_code = UPPER(LTRIM(RTRIM(usage.provider_code)))
          AND candidate.unit_code = UPPER(LTRIM(RTRIM(usage.unit_code)))
          AND (candidate.operation_code IS NULL OR candidate.operation_code = UPPER(LTRIM(RTRIM(usage.operation_code))))
          AND candidate.effective_from_utc <= usage.occurred_at_utc
          AND (candidate.effective_to_utc IS NULL OR candidate.effective_to_utc > usage.occurred_at_utc)
        ORDER BY
            CASE WHEN candidate.operation_code = UPPER(LTRIM(RTRIM(usage.operation_code))) THEN 1 ELSE 0 END DESC,
            candidate.effective_from_utc DESC
    ) rate
    OUTER APPLY
    (
        SELECT TOP (1) subscription.plan_id, subscription.subscription_id
        FROM dbo.user_subscriptions subscription
        WHERE subscription.user_id = usage.user_id
          AND subscription.starts_at_utc <= usage.occurred_at_utc
          AND (subscription.ends_at_utc IS NULL OR subscription.ends_at_utc > usage.occurred_at_utc)
        ORDER BY subscription.starts_at_utc DESC
    ) subscription
    CROSS APPLY
    (
        SELECT (CASE WHEN usage.quantity > 0 THEN usage.quantity ELSE 0 END)
            * rate.flat_unit_cost AS raw_cost
    ) calculated
    WHERE usage.cost_status_code = 'UNPRICED';

    IF (SELECT COUNT(*) FROM dbo.service_plans WHERE plan_code IN ('FREE', 'STARTER', 'PRO', 'BUSINESS', 'STUDIO')) <> 5
    BEGIN
        THROW 51000, 'V12 plan catalog validation failed.', 1;
    END;

    IF EXISTS
    (
        SELECT 1
        FROM dbo.service_plans service_plan
        JOIN dbo.service_plan_cloud_policies policy ON policy.plan_id = service_plan.plan_id
        WHERE service_plan.plan_code IN ('FREE', 'STARTER', 'PRO', 'BUSINESS', 'STUDIO')
          AND policy.allowed_models_json LIKE N'%"*"%'
    )
    BEGIN
        THROW 51000, 'V12 wildcard model validation failed.', 1;
    END;

    IF EXISTS
    (
        SELECT 1
        FROM dbo.service_plans
        WHERE plan_code IN ('FREE', 'STARTER', 'PRO', 'BUSINESS', 'STUDIO')
          AND features_json LIKE N'%batch.process%'
    )
    BEGIN
        THROW 51000, 'V12 batch feature validation failed.', 1;
    END;

    IF EXISTS (SELECT 1 FROM dbo.cloud_usage_ledger WHERE cost_status_code = 'UNPRICED')
       OR EXISTS (SELECT 1 FROM dbo.usage_records WHERE cost_status_code = 'UNPRICED')
    BEGIN
        THROW 51000, 'V12 finance backfill did not reach full cost coverage.', 1;
    END;

    DECLARE @cancelled_order_count INT = (SELECT COUNT(*) FROM @cancelled_orders);
    DECLARE @audit_details NVARCHAR(MAX) =
    (
        SELECT
            12 AS migrationVersion,
            N'Commercial plans, model allowlists and API cost rates' AS migrationName,
            @cancelled_order_count AS cancelledOldPriceOrders,
            JSON_QUERY(@before_state) AS beforeState,
            JSON_QUERY
            ((
                SELECT plan_code, price_amount, monthly_quota_minutes,
                    max_video_minutes, monthly_token_limit
                FROM @plan_seed
                ORDER BY price_amount, plan_code
                FOR JSON PATH
            )) AS appliedCatalog
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
    );

    INSERT INTO dbo.security_audit_logs
        (user_id, event_code, outcome_code, details_json, created_at_utc)
    VALUES
        (@admin_id, 'ADMIN_PRICING_CATALOG_V12', 'SUCCESS', @audit_details, @now_utc);

    IF NOT EXISTS (SELECT 1 FROM dbo.schema_versions WHERE version_no = 12)
    BEGIN
        INSERT INTO dbo.schema_versions (version_no, version_name)
        VALUES (12, N'Commercial plans, model allowlists and API cost rates');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

PRINT N'SUBVID pricing catalog V12 deployed successfully.';
GO
