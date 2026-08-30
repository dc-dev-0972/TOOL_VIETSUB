/*
    TOOL_VIETSUB - Server-managed Cloud translation proxy V13
    Target: Microsoft SQL Server 2019+

    Additive and idempotent. Deploy schemas V1 through V12 first.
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
    OR OBJECT_ID(N'dbo.cloud_usage_reservations', N'U') IS NULL
    OR OBJECT_ID(N'dbo.cloud_usage_ledger', N'U') IS NULL
BEGIN
    THROW 51000, 'Deploy TOOL_VIETSUB schemas V1 through V12 before Cloud translation proxy V13.', 1;
END;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.schema_versions
    WHERE version_no = 13
      AND version_name <> N'Server-managed Cloud translation proxy'
)
BEGIN
    THROW 51000, 'Schema version 13 is already used by another migration.', 1;
END;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.cloud_translation_jobs', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.cloud_translation_jobs
        (
            translation_job_id         UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_id DEFAULT NEWSEQUENTIALID(),
            request_id                 UNIQUEIDENTIFIER NOT NULL,
            user_id                    UNIQUEIDENTIFIER NOT NULL,
            project_id                 UNIQUEIDENTIFIER NULL,
            local_job_id               UNIQUEIDENTIFIER NULL,
            reservation_id             UNIQUEIDENTIFIER NOT NULL,
            provider_code              VARCHAR(30)      NOT NULL,
            model_id                   NVARCHAR(160)    NOT NULL,
            status_code                VARCHAR(20)      NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_status DEFAULT 'QUEUED',
            request_hash               CHAR(64)         NOT NULL,
            encrypted_request_payload  NVARCHAR(MAX)    NOT NULL,
            encrypted_result_payload   NVARCHAR(MAX)    NULL,
            estimated_input_units      DECIMAL(20,0)    NOT NULL,
            estimated_output_units     DECIMAL(20,0)    NOT NULL,
            actual_input_units         DECIMAL(20,0)    NULL,
            actual_output_units        DECIMAL(20,0)    NULL,
            cached_input_units         DECIMAL(20,0)    NULL,
            api_request_count          INT              NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_api_requests DEFAULT 0,
            retry_request_count        INT              NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_retry_requests DEFAULT 0,
            usage_source_code          VARCHAR(20)      NULL,
            error_code                 VARCHAR(80)      NULL,
            error_message              NVARCHAR(500)    NULL,
            attempt_count              INT              NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_attempts DEFAULT 0,
            lease_id                   UNIQUEIDENTIFIER NULL,
            lease_expires_at_utc       DATETIME2(3)     NULL,
            created_at_utc             DATETIME2(3)     NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_created DEFAULT SYSUTCDATETIME(),
            updated_at_utc             DATETIME2(3)     NOT NULL
                CONSTRAINT DF_cloud_translation_jobs_updated DEFAULT SYSUTCDATETIME(),
            started_at_utc             DATETIME2(3)     NULL,
            completed_at_utc           DATETIME2(3)     NULL,
            result_expires_at_utc      DATETIME2(3)     NULL,
            row_version                ROWVERSION       NOT NULL,

            CONSTRAINT PK_cloud_translation_jobs
                PRIMARY KEY CLUSTERED (translation_job_id),
            CONSTRAINT FK_cloud_translation_jobs_user
                FOREIGN KEY (user_id) REFERENCES dbo.users(user_id),
            CONSTRAINT FK_cloud_translation_jobs_reservation
                FOREIGN KEY (reservation_id)
                REFERENCES dbo.cloud_usage_reservations(reservation_id),
            CONSTRAINT CK_cloud_translation_jobs_provider
                CHECK (provider_code IN ('openai', 'gemini', 'deepseek', 'groq')),
            CONSTRAINT CK_cloud_translation_jobs_status
                CHECK (status_code IN
                    ('QUEUED', 'PROCESSING', 'SETTLING', 'SUCCEEDED',
                     'FAILED', 'UNKNOWN', 'CANCELLED')),
            CONSTRAINT CK_cloud_translation_jobs_request_hash
                CHECK (request_hash NOT LIKE '%[^0-9a-f]%'),
            CONSTRAINT CK_cloud_translation_jobs_estimates
                CHECK (estimated_input_units >= 0 AND estimated_output_units >= 0),
            CONSTRAINT CK_cloud_translation_jobs_actual
                CHECK ((actual_input_units IS NULL OR actual_input_units >= 0)
                    AND (actual_output_units IS NULL OR actual_output_units >= 0)
                    AND (cached_input_units IS NULL OR cached_input_units >= 0)),
            CONSTRAINT CK_cloud_translation_jobs_counts
                CHECK (api_request_count >= 0
                    AND retry_request_count >= 0
                    AND attempt_count >= 0),
            CONSTRAINT CK_cloud_translation_jobs_usage_source
                CHECK (usage_source_code IS NULL
                    OR usage_source_code IN ('PROVIDER', 'ESTIMATED'))
        );
    END;

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.cloud_translation_jobs')
          AND name = N'UQ_cloud_translation_jobs_user_request'
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UQ_cloud_translation_jobs_user_request
            ON dbo.cloud_translation_jobs (user_id, request_id);
    END;

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.cloud_translation_jobs')
          AND name = N'UQ_cloud_translation_jobs_reservation'
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UQ_cloud_translation_jobs_reservation
            ON dbo.cloud_translation_jobs (reservation_id);
    END;

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.cloud_translation_jobs')
          AND name = N'IX_cloud_translation_jobs_worker'
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_cloud_translation_jobs_worker
            ON dbo.cloud_translation_jobs
                (status_code, lease_expires_at_utc, created_at_utc)
            INCLUDE (translation_job_id, user_id, reservation_id, provider_code, model_id);
    END;

    IF NOT EXISTS (SELECT 1 FROM dbo.schema_versions WHERE version_no = 13)
    BEGIN
        INSERT INTO dbo.schema_versions (version_no, version_name)
        VALUES (13, N'Server-managed Cloud translation proxy');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

PRINT N'TOOL_VIETSUB Cloud translation proxy V13 deployed successfully.';
GO
