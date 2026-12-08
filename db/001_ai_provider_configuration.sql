-- Initial schema for a new SQL Server installation. Run against MoodleReactDev,
-- never against an existing Moodle database: Moodle owns its own schema there.
IF OBJECT_ID(N'dbo.mdl_ai_providers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.mdl_ai_providers (
        id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_mdl_ai_providers PRIMARY KEY,
        name NVARCHAR(255) NOT NULL,
        provider NVARCHAR(255) NOT NULL,
        enabled INT NOT NULL CONSTRAINT DF_mdl_ai_providers_enabled DEFAULT (0),
        config NVARCHAR(MAX) NOT NULL CONSTRAINT DF_mdl_ai_providers_config DEFAULT (N'{}'),
        actionconfig NVARCHAR(MAX) NOT NULL CONSTRAINT DF_mdl_ai_providers_actionconfig DEFAULT (N'')
    );
END;
