-- Fresh-install text assignments, submissions, and grades. Run after 003.
IF OBJECT_ID(N'dbo.lms_assignments', N'U') IS NULL
    CREATE TABLE dbo.lms_assignments (
        id INT IDENTITY(1,1) PRIMARY KEY,
        section_id INT NOT NULL REFERENCES dbo.lms_sections(id) ON DELETE CASCADE,
        title NVARCHAR(255) NOT NULL,
        instructions NVARCHAR(MAX) NOT NULL,
        due_at DATETIME2 NULL,
        is_published BIT NOT NULL DEFAULT 0,
        updated_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_submissions', N'U') IS NULL
    CREATE TABLE dbo.lms_submissions (
        assignment_id INT NOT NULL REFERENCES dbo.lms_assignments(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        body NVARCHAR(MAX) NOT NULL,
        submitted_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        grade DECIMAL(5,2) NULL CHECK (grade BETWEEN 0 AND 100),
        feedback NVARCHAR(4000) NULL,
        graded_at DATETIME2 NULL,
        CONSTRAINT PK_lms_submissions PRIMARY KEY (assignment_id, user_id)
    );
