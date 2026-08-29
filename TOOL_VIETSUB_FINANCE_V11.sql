/*
    TOOL_VIETSUB - Financial analytics, usage cost snapshots and adjustments V11
    Target: Microsoft SQL Server 2019+

    Additive and idempotent. Deploy the purchase and cloud schemas first.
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
    OR OBJECT_ID(N'dbo.users', N'U') IS NULL
    OR OBJECT_ID(N'dbo.purchase_orders', N'U') IS NULL
    OR OBJECT_ID(N'dbo.purchase_payment_transactions', N'U') IS NULL
    OR OBJECT_ID(N'dbo.usage_records', N'U') IS NULL
    OR OBJECT_ID(N'dbo.cloud_usage_ledger', N'U') IS NULL
BEGIN
    THROW 51000, 'Deploy TOOL_VIETSUB schemas V1 through V9 before financial schema V11.', 1;
END;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.schema_versions
    WHERE version_no = 11
      AND version_name <> N'Financial analytics and immutable cost snapshots'
)
BEGIN
    THROW 51000, 'Schema version 11 is already used by another migration.', 1;
END;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.financial_cost_rates', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.financial_cost_rates
        (
            cost_rate_id                  UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT DF_financial_cost_rates_id DEFAULT NEWSEQUENTIALID(),
            rate_type_code                VARCHAR(20)      NOT NULL,
            display_name                  NVARCHAR(120)    NOT NULL,
            provider_code                 VARCHAR(30)      NOT NULL,
            model_id                      NVARCHAR(160)    NULL,
            operation_code                VARCHAR(40)      NULL,
            unit_code                     VARCHAR(30)      NOT NULL,
            input_cost_per_million        DECIMAL(19,8)    NOT NULL
                CONSTRAINT DF_financial_cost_rates_input DEFAULT 0,
            output_cost_per_million       DECIMAL(19,8)    NOT NULL
                CONSTRAINT DF_financial_cost_rates_output DEFAULT 0,
            cached_input_cost_per_million DECIMAL(19,8)    NOT NULL
                CONSTRAINT DF_financial_cost_rates_cached DEFAULT 0,
            request_unit_cost             DECIMAL(19,8)    NOT NULL
                CONSTRAINT DF_financial_cost_rates_request DEFAULT 0,
            flat_unit_cost                DECIMAL(19,8)    NOT NULL
                CONSTRAINT DF_financial_cost_rates_flat DEFAULT 0,
            currency_code                 CHAR(3)          NOT NULL,
            exchange_rate_to_vnd          DECIMAL(19,8)    NOT NULL,
            effective_from_utc            DATETIME2(3)     NOT NULL,
            effective_to_utc              DATETIME2(3)     NULL,
            is_active                     BIT              NOT NULL
                CONSTRAINT DF_financial_cost_rates_active DEFAULT 1,
            created_by_admin_id           UNIQUEIDENTIFIER NOT NULL,
            created_at_utc                DATETIME2(3)     NOT NULL
                CONSTRAINT DF_financial_cost_rates_created DEFAULT SYSUTCDATETIME(),
            updated_at_utc                DATETIME2(3)     NOT NULL
                CONSTRAINT DF_financial_cost_rates_updated DEFAULT SYSUTCDATETIME(),
            row_version                   ROWVERSION       NOT NULL,

            CONSTRAINT PK_financial_cost_rates PRIMARY KEY CLUSTERED (cost_rate_id),
            CONSTRAINT FK_financial_cost_rates_admin
                FOREIGN KEY (created_by_admin_id) REFERENCES dbo.users(user_id),
            CONSTRAINT CK_financial_cost_rates_type
                CHECK (rate_type_code IN ('CLOUD_TOKEN', 'USAGE_UNIT')),
            CONSTRAINT CK_financial_cost_rates_values
                CHECK (input_cost_per_million >= 0
                    AND output_cost_per_million >= 0
                    AND cached_input_cost_per_million >= 0
                    AND request_unit_cost >= 0
                    AND flat_unit_cost >= 0
                    AND exchange_rate_to_vnd > 0),
            CONSTRAINT CK_financial_cost_rates_period
                CHECK (effective_to_utc IS NULL OR effective_to_utc >= effective_from_utc)
        );

        CREATE NONCLUSTERED INDEX IX_financial_cost_rates_lookup
            ON dbo.financial_cost_rates(rate_type_code, provider_code, effective_from_utc DESC)
            INCLUDE (model_id, operation_code, unit_code, effective_to_utc, is_active,
                input_cost_per_million, output_cost_per_million,
                cached_input_cost_per_million, request_unit_cost, flat_unit_cost,
                currency_code, exchange_rate_to_vnd);
    END;

    IF OBJECT_ID(N'dbo.financial_adjustments', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.financial_adjustments
        (
            adjustment_id          UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT DF_financial_adjustments_id DEFAULT NEWSEQUENTIALID(),
            adjustment_type_code   VARCHAR(24)      NOT NULL,
            order_id               UNIQUEIDENTIFIER NULL,
            payment_transaction_id UNIQUEIDENTIFIER NULL,
            description            NVARCHAR(300)    NOT NULL,
            amount                 DECIMAL(19,6)    NOT NULL,
            currency_code          CHAR(3)          NOT NULL,
            exchange_rate_to_vnd   DECIMAL(19,8)    NOT NULL,
            amount_vnd             DECIMAL(19,2)    NOT NULL,
            occurred_at_utc        DATETIME2(3)     NOT NULL,
            status_code            VARCHAR(12)      NOT NULL
                CONSTRAINT DF_financial_adjustments_status DEFAULT 'ACTIVE',
            created_by_admin_id     UNIQUEIDENTIFIER NOT NULL,
            voided_by_admin_id      UNIQUEIDENTIFIER NULL,
            voided_at_utc           DATETIME2(3)     NULL,
            created_at_utc          DATETIME2(3)     NOT NULL
                CONSTRAINT DF_financial_adjustments_created DEFAULT SYSUTCDATETIME(),
            updated_at_utc          DATETIME2(3)     NOT NULL
                CONSTRAINT DF_financial_adjustments_updated DEFAULT SYSUTCDATETIME(),
            row_version             ROWVERSION       NOT NULL,

            CONSTRAINT PK_financial_adjustments PRIMARY KEY CLUSTERED (adjustment_id),
            CONSTRAINT FK_financial_adjustments_order
                FOREIGN KEY (order_id) REFERENCES dbo.purchase_orders(order_id),
            CONSTRAINT FK_financial_adjustments_payment
                FOREIGN KEY (payment_transaction_id)
                REFERENCES dbo.purchase_payment_transactions(payment_transaction_id),
            CONSTRAINT FK_financial_adjustments_created_admin
                FOREIGN KEY (created_by_admin_id) REFERENCES dbo.users(user_id),
            CONSTRAINT FK_financial_adjustments_voided_admin
                FOREIGN KEY (voided_by_admin_id) REFERENCES dbo.users(user_id),
            CONSTRAINT CK_financial_adjustments_type
                CHECK (adjustment_type_code IN ('REFUND', 'PAYMENT_FEE', 'OPERATING_COST', 'OTHER_COST')),
            CONSTRAINT CK_financial_adjustments_status
                CHECK (status_code IN ('ACTIVE', 'VOID')),
            CONSTRAINT CK_financial_adjustments_amount
                CHECK (amount > 0 AND exchange_rate_to_vnd > 0 AND amount_vnd >= 0),
            CONSTRAINT CK_financial_adjustments_void
                CHECK ((status_code = 'ACTIVE' AND voided_at_utc IS NULL AND voided_by_admin_id IS NULL)
                    OR (status_code = 'VOID' AND voided_at_utc IS NOT NULL AND voided_by_admin_id IS NOT NULL))
        );

        CREATE NONCLUSTERED INDEX IX_financial_adjustments_period
            ON dbo.financial_adjustments(occurred_at_utc DESC, status_code)
            INCLUDE (adjustment_type_code, amount_vnd, order_id, payment_transaction_id);
        CREATE NONCLUSTERED INDEX IX_financial_adjustments_order
            ON dbo.financial_adjustments(order_id, status_code)
            INCLUDE (adjustment_type_code, amount_vnd, occurred_at_utc);
    END;

    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'plan_id') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD plan_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'subscription_id') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD subscription_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'cost_rate_id') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD cost_rate_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'cost_amount') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD cost_amount DECIMAL(19,6) NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'cost_currency_code') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD cost_currency_code CHAR(3) NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'exchange_rate_to_vnd') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD exchange_rate_to_vnd DECIMAL(19,8) NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'cost_amount_vnd') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD cost_amount_vnd DECIMAL(19,2) NULL;
    IF COL_LENGTH(N'dbo.cloud_usage_ledger', N'cost_status_code') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger ADD cost_status_code VARCHAR(20) NOT NULL
            CONSTRAINT DF_cloud_usage_ledger_cost_status DEFAULT 'UNPRICED';

    IF COL_LENGTH(N'dbo.usage_records', N'plan_id') IS NULL
        ALTER TABLE dbo.usage_records ADD plan_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.usage_records', N'subscription_id') IS NULL
        ALTER TABLE dbo.usage_records ADD subscription_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.usage_records', N'cost_rate_id') IS NULL
        ALTER TABLE dbo.usage_records ADD cost_rate_id UNIQUEIDENTIFIER NULL;
    IF COL_LENGTH(N'dbo.usage_records', N'exchange_rate_to_vnd') IS NULL
        ALTER TABLE dbo.usage_records ADD exchange_rate_to_vnd DECIMAL(19,8) NULL;
    IF COL_LENGTH(N'dbo.usage_records', N'total_cost_vnd') IS NULL
        ALTER TABLE dbo.usage_records ADD total_cost_vnd DECIMAL(19,2) NULL;
    IF COL_LENGTH(N'dbo.usage_records', N'cost_status_code') IS NULL
        ALTER TABLE dbo.usage_records ADD cost_status_code VARCHAR(20) NOT NULL
            CONSTRAINT DF_usage_records_cost_status DEFAULT 'UNPRICED';

    IF OBJECT_ID(N'dbo.FK_cloud_usage_ledger_cost_rate', N'F') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger WITH CHECK ADD CONSTRAINT FK_cloud_usage_ledger_cost_rate
            FOREIGN KEY (cost_rate_id) REFERENCES dbo.financial_cost_rates(cost_rate_id);
    IF OBJECT_ID(N'dbo.FK_cloud_usage_ledger_plan', N'F') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger WITH CHECK ADD CONSTRAINT FK_cloud_usage_ledger_plan
            FOREIGN KEY (plan_id) REFERENCES dbo.service_plans(plan_id);
    IF OBJECT_ID(N'dbo.FK_cloud_usage_ledger_subscription', N'F') IS NULL
        ALTER TABLE dbo.cloud_usage_ledger WITH CHECK ADD CONSTRAINT FK_cloud_usage_ledger_subscription
            FOREIGN KEY (subscription_id) REFERENCES dbo.user_subscriptions(subscription_id);
    IF OBJECT_ID(N'dbo.FK_usage_records_cost_rate', N'F') IS NULL
        ALTER TABLE dbo.usage_records WITH CHECK ADD CONSTRAINT FK_usage_records_cost_rate
            FOREIGN KEY (cost_rate_id) REFERENCES dbo.financial_cost_rates(cost_rate_id);
    IF OBJECT_ID(N'dbo.FK_usage_records_plan', N'F') IS NULL
        ALTER TABLE dbo.usage_records WITH CHECK ADD CONSTRAINT FK_usage_records_plan
            FOREIGN KEY (plan_id) REFERENCES dbo.service_plans(plan_id);
    IF OBJECT_ID(N'dbo.FK_usage_records_subscription', N'F') IS NULL
        ALTER TABLE dbo.usage_records WITH CHECK ADD CONSTRAINT FK_usage_records_subscription
            FOREIGN KEY (subscription_id) REFERENCES dbo.user_subscriptions(subscription_id);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.cloud_usage_ledger') AND name = N'IX_cloud_usage_ledger_finance_period')
        CREATE NONCLUSTERED INDEX IX_cloud_usage_ledger_finance_period
            ON dbo.cloud_usage_ledger(occurred_at_utc DESC, cost_status_code)
            INCLUDE (plan_id, provider_code, model_id, cost_amount_vnd, total_units, api_request_count);
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.usage_records') AND name = N'IX_usage_records_finance_period')
        CREATE NONCLUSTERED INDEX IX_usage_records_finance_period
            ON dbo.usage_records(occurred_at_utc DESC, cost_status_code)
            INCLUDE (plan_id, provider_code, operation_code, unit_code, total_cost_vnd, quantity);

    IF NOT EXISTS (SELECT 1 FROM dbo.schema_versions WHERE version_no = 11)
    BEGIN
        INSERT INTO dbo.schema_versions (version_no, version_name)
        VALUES (11, N'Financial analytics and immutable cost snapshots');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

PRINT N'TOOL_VIETSUB financial schema V11 deployed successfully.';
GO
