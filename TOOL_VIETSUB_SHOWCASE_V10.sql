/*
    TOOL_VIETSUB - Admin-managed public showcase videos V10
    Target: Microsoft SQL Server 2019+

    Additive and idempotent. The media files are stored outside the database;
    this table stores metadata, publication state, checksums, and audit actors.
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
BEGIN
    THROW 51000, 'Deploy the TOOL_VIETSUB base and authentication schemas before showcase schema V10.', 1;
END;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.schema_versions
    WHERE version_no = 10
      AND version_name <> N'Admin-managed public showcase videos'
)
BEGIN
    THROW 51000, 'Schema version 10 is already used by another migration.', 1;
END;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.marketing_showcase_videos', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.marketing_showcase_videos
        (
            showcase_video_id      UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT DF_showcase_videos_id DEFAULT NEWSEQUENTIALID(),
            category_code          VARCHAR(30)      NOT NULL,
            title                  NVARCHAR(120)    NOT NULL,
            description            NVARCHAR(500)    NOT NULL,
            original_file_name     NVARCHAR(260)    NOT NULL,
            stored_file_name       VARCHAR(80)      NOT NULL,
            content_type           VARCHAR(50)      NOT NULL,
            file_size_bytes        BIGINT           NOT NULL,
            checksum_sha256        VARCHAR(64)      NOT NULL,
            poster_file_name       VARCHAR(80)      NULL,
            poster_content_type    VARCHAR(50)      NULL,
            poster_size_bytes      BIGINT           NULL,
            poster_checksum_sha256 VARCHAR(64)      NULL,
            status_code            VARCHAR(20)      NOT NULL
                CONSTRAINT DF_showcase_videos_status DEFAULT 'DRAFT',
            sort_order             INT              NOT NULL
                CONSTRAINT DF_showcase_videos_sort DEFAULT 0,
            created_by_user_id     UNIQUEIDENTIFIER NOT NULL,
            updated_by_user_id     UNIQUEIDENTIFIER NOT NULL,
            published_at_utc       DATETIME2(3)     NULL,
            created_at_utc         DATETIME2(3)     NOT NULL
                CONSTRAINT DF_showcase_videos_created_at DEFAULT SYSUTCDATETIME(),
            updated_at_utc         DATETIME2(3)     NOT NULL
                CONSTRAINT DF_showcase_videos_updated_at DEFAULT SYSUTCDATETIME(),
            deleted_at_utc         DATETIME2(3)     NULL,
            row_version            ROWVERSION       NOT NULL,

            CONSTRAINT PK_marketing_showcase_videos
                PRIMARY KEY CLUSTERED (showcase_video_id),
            CONSTRAINT FK_showcase_videos_created_by
                FOREIGN KEY (created_by_user_id) REFERENCES dbo.users(user_id),
            CONSTRAINT FK_showcase_videos_updated_by
                FOREIGN KEY (updated_by_user_id) REFERENCES dbo.users(user_id),
            CONSTRAINT CK_showcase_videos_category
                CHECK (category_code IN ('OCR', 'TRANSLATE', 'VOICE', 'CLEAN', 'BATCH')),
            CONSTRAINT CK_showcase_videos_status
                CHECK (status_code IN ('DRAFT', 'PUBLISHED', 'HIDDEN')),
            CONSTRAINT CK_showcase_videos_title
                CHECK (LEN(LTRIM(RTRIM(title))) > 0),
            CONSTRAINT CK_showcase_videos_description
                CHECK (LEN(LTRIM(RTRIM(description))) > 0),
            CONSTRAINT CK_showcase_videos_file_size
                CHECK (file_size_bytes > 0),
            CONSTRAINT CK_showcase_videos_sort
                CHECK (sort_order BETWEEN 0 AND 10000),
            CONSTRAINT CK_showcase_videos_content_type
                CHECK (content_type IN ('video/mp4', 'video/webm')),
            CONSTRAINT CK_showcase_videos_checksum
                CHECK (LEN(checksum_sha256) = 64),
            CONSTRAINT CK_showcase_videos_poster_metadata
                CHECK
                (
                    (poster_file_name IS NULL
                        AND poster_content_type IS NULL
                        AND poster_size_bytes IS NULL
                        AND poster_checksum_sha256 IS NULL)
                    OR
                    (poster_file_name IS NOT NULL
                        AND poster_content_type IN ('image/jpeg', 'image/png', 'image/webp')
                        AND poster_size_bytes > 0
                        AND LEN(poster_checksum_sha256) = 64)
                )
        );

        CREATE UNIQUE INDEX UX_showcase_videos_stored_file
            ON dbo.marketing_showcase_videos(stored_file_name);

        CREATE UNIQUE INDEX UX_showcase_videos_poster_file
            ON dbo.marketing_showcase_videos(poster_file_name)
            WHERE poster_file_name IS NOT NULL;

        CREATE UNIQUE INDEX UX_showcase_videos_published_category
            ON dbo.marketing_showcase_videos(category_code)
            WHERE status_code = 'PUBLISHED' AND deleted_at_utc IS NULL;

        CREATE NONCLUSTERED INDEX IX_showcase_videos_category_status
            ON dbo.marketing_showcase_videos(category_code, status_code, sort_order)
            INCLUDE (title, description, published_at_utc, updated_at_utc)
            WHERE deleted_at_utc IS NULL;
    END;

    IF NOT EXISTS (SELECT 1 FROM dbo.schema_versions WHERE version_no = 10)
    BEGIN
        INSERT INTO dbo.schema_versions (version_no, version_name)
        VALUES (10, N'Admin-managed public showcase videos');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

PRINT N'TOOL_VIETSUB showcase schema V10 deployed successfully.';
GO
