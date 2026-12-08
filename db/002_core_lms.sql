-- Fresh-install SQL Server schema. Apply after 001; do not run on a Moodle database.
IF OBJECT_ID(N'dbo.lms_users', N'U') IS NULL
    CREATE TABLE dbo.lms_users (
        id INT IDENTITY(1,1) PRIMARY KEY,
        email NVARCHAR(320) NOT NULL UNIQUE,
        display_name NVARCHAR(200) NOT NULL,
        password_hash NVARCHAR(MAX) NOT NULL,
        role NVARCHAR(20) NOT NULL CHECK (role IN (N'admin', N'teacher', N'student')),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_sessions', N'U') IS NULL
    CREATE TABLE dbo.lms_sessions (
        token_hash VARBINARY(32) NOT NULL PRIMARY KEY,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id) ON DELETE CASCADE,
        expires_at DATETIME2 NOT NULL
    );
IF OBJECT_ID(N'dbo.lms_courses', N'U') IS NULL
    CREATE TABLE dbo.lms_courses (
        id INT IDENTITY(1,1) PRIMARY KEY,
        title NVARCHAR(255) NOT NULL,
        summary NVARCHAR(2000) NOT NULL DEFAULT N'',
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_enrolments', N'U') IS NULL
    CREATE TABLE dbo.lms_enrolments (
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        role NVARCHAR(20) NOT NULL CHECK (role IN (N'teacher', N'student')),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_enrolments PRIMARY KEY (course_id, user_id)
    );
