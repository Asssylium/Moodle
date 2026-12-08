-- Fresh-install course files. Run after 002.
-- Small files are stored in SQL Server; larger-scale storage needs a later design.
IF OBJECT_ID(N'dbo.lms_course_files', N'U') IS NULL
    CREATE TABLE dbo.lms_course_files (
        id INT IDENTITY(1,1) PRIMARY KEY,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        uploaded_by INT NOT NULL REFERENCES dbo.lms_users(id),
        file_name NVARCHAR(255) NOT NULL,
        content VARBINARY(MAX) NOT NULL,
        size_bytes INT NOT NULL CHECK (size_bytes BETWEEN 1 AND 10485760),
        is_published BIT NOT NULL DEFAULT 0,
        uploaded_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
