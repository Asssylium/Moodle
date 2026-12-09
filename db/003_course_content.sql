-- Fresh-install course sections and text pages. Run after 002.
IF OBJECT_ID(N'dbo.lms_sections', N'U') IS NULL
    CREATE TABLE dbo.lms_sections (
        id INT IDENTITY(1,1) PRIMARY KEY,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        title NVARCHAR(255) NOT NULL,
        position INT NOT NULL DEFAULT 0
    );
IF OBJECT_ID(N'dbo.lms_pages', N'U') IS NULL
    CREATE TABLE dbo.lms_pages (
        id INT IDENTITY(1,1) PRIMARY KEY,
        section_id INT NOT NULL REFERENCES dbo.lms_sections(id) ON DELETE CASCADE,
        title NVARCHAR(255) NOT NULL,
        body NVARCHAR(MAX) NOT NULL,
        is_published BIT NOT NULL DEFAULT 0,
        position INT NOT NULL DEFAULT 0,
        updated_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
