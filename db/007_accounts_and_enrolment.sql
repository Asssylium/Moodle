-- Fresh-install account status and course self-enrolment. Run after 002.
IF COL_LENGTH(N'dbo.lms_users', N'is_active') IS NULL
    ALTER TABLE dbo.lms_users ADD is_active BIT NOT NULL
        CONSTRAINT DF_lms_users_is_active DEFAULT (1);
IF OBJECT_ID(N'dbo.lms_self_enrolment', N'U') IS NULL
    CREATE TABLE dbo.lms_self_enrolment (
        course_id INT NOT NULL PRIMARY KEY REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        enabled BIT NOT NULL DEFAULT 0,
        key_hash NVARCHAR(MAX) NOT NULL
    );
