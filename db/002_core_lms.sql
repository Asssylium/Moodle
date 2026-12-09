-- Fresh-install SQL Server schema. Apply after 001; do not run on a Moodle database.
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.lms_users', N'U') IS NULL
    CREATE TABLE dbo.lms_users (
        id INT IDENTITY(1,1) PRIMARY KEY,
        email NVARCHAR(320) NOT NULL UNIQUE,
        display_name NVARCHAR(200) NOT NULL,
        password_hash NVARCHAR(MAX) NOT NULL,
        role NVARCHAR(20) NOT NULL CHECK (role IN (N'admin', N'teacher', N'student')),
        must_change_password BIT NOT NULL DEFAULT (0),
        is_suspended BIT NOT NULL DEFAULT (0),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF COL_LENGTH(N'dbo.lms_users', N'must_change_password') IS NULL
    ALTER TABLE dbo.lms_users ADD must_change_password BIT NOT NULL
        CONSTRAINT DF_lms_users_must_change_password DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_users', N'is_suspended') IS NULL
    ALTER TABLE dbo.lms_users ADD is_suspended BIT NOT NULL
        CONSTRAINT DF_lms_users_is_suspended DEFAULT (0);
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
        visible BIT NOT NULL CONSTRAINT DF_lms_courses_visible DEFAULT (1),
        group_mode TINYINT NOT NULL CONSTRAINT DF_lms_courses_group_mode DEFAULT (0),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF COL_LENGTH(N'dbo.lms_courses', N'visible') IS NULL
    ALTER TABLE dbo.lms_courses ADD visible BIT NOT NULL
        CONSTRAINT DF_lms_courses_visible DEFAULT (1);
IF COL_LENGTH(N'dbo.lms_courses', N'group_mode') IS NULL
    ALTER TABLE dbo.lms_courses ADD group_mode TINYINT NOT NULL
        CONSTRAINT DF_lms_courses_group_mode DEFAULT (0);
IF OBJECT_ID(N'dbo.lms_enrolments', N'U') IS NULL
    CREATE TABLE dbo.lms_enrolments (
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        role NVARCHAR(20) NOT NULL CHECK (role IN (N'teacher', N'student')),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_enrolments PRIMARY KEY (course_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_sections', N'U') IS NULL
    CREATE TABLE dbo.lms_sections (
        id INT IDENTITY(1,1) PRIMARY KEY,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        section_number INT NOT NULL CHECK (section_number BETWEEN 0 AND 999),
        name NVARCHAR(255) NOT NULL,
        summary NVARCHAR(2000) NOT NULL DEFAULT N'',
        visible BIT NOT NULL CONSTRAINT DF_lms_sections_visible DEFAULT (1),
        availability_json NVARCHAR(MAX) NULL,
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_lms_sections_course_number UNIQUE (course_id, section_number)
    );
IF COL_LENGTH(N'dbo.lms_sections', N'visible') IS NULL
    ALTER TABLE dbo.lms_sections ADD visible BIT NOT NULL
        CONSTRAINT DF_lms_sections_visible DEFAULT (1);
IF COL_LENGTH(N'dbo.lms_sections', N'availability_json') IS NULL
    ALTER TABLE dbo.lms_sections ADD availability_json NVARCHAR(MAX) NULL;
IF OBJECT_ID(N'dbo.lms_activities', N'U') IS NULL
    CREATE TABLE dbo.lms_activities (
        id INT IDENTITY(1,1) PRIMARY KEY,
        section_id INT NOT NULL REFERENCES dbo.lms_sections(id) ON DELETE CASCADE,
        type NVARCHAR(20) NOT NULL,
        title NVARCHAR(255) NOT NULL,
        content NVARCHAR(MAX) NOT NULL DEFAULT N'',
        url NVARCHAR(2048) NULL,
        source_plugin NVARCHAR(100) NULL,
        visible BIT NOT NULL CONSTRAINT DF_lms_activities_visible DEFAULT (1),
        availability_json NVARCHAR(MAX) NULL,
        group_mode TINYINT NOT NULL CONSTRAINT DF_lms_activities_group_mode DEFAULT (0),
        group_members_only BIT NOT NULL CONSTRAINT DF_lms_activities_group_members_only DEFAULT (0),
        grouping_source_key CHAR(64) NULL,
        grouping_source_id BIGINT NULL,
        quiz_max_attempts TINYINT NOT NULL CONSTRAINT DF_lms_activities_quiz_max_attempts DEFAULT (3),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_lms_activities_type CHECK (
            (type = N'url' AND url IS NOT NULL) OR
            (type IN (N'page', N'assignment', N'quiz', N'forum', N'choice', N'glossary', N'legacy') AND url IS NULL)),
        CONSTRAINT CK_lms_activities_quiz_attempts CHECK (quiz_max_attempts BETWEEN 1 AND 10)
    );
IF COL_LENGTH(N'dbo.lms_activities', N'source_plugin') IS NULL
    ALTER TABLE dbo.lms_activities ADD source_plugin NVARCHAR(100) NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'visible') IS NULL
    ALTER TABLE dbo.lms_activities ADD visible BIT NOT NULL
        CONSTRAINT DF_lms_activities_visible DEFAULT (1);
IF COL_LENGTH(N'dbo.lms_activities', N'availability_json') IS NULL
    ALTER TABLE dbo.lms_activities ADD availability_json NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'group_mode') IS NULL
    ALTER TABLE dbo.lms_activities ADD group_mode TINYINT NOT NULL
        CONSTRAINT DF_lms_activities_group_mode DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'group_members_only') IS NULL
    ALTER TABLE dbo.lms_activities ADD group_members_only BIT NOT NULL
        CONSTRAINT DF_lms_activities_group_members_only DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'grouping_source_key') IS NULL
    ALTER TABLE dbo.lms_activities ADD grouping_source_key CHAR(64) NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'grouping_source_id') IS NULL
    ALTER TABLE dbo.lms_activities ADD grouping_source_id BIGINT NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_max_attempts') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_max_attempts TINYINT NOT NULL
        CONSTRAINT DF_lms_activities_quiz_max_attempts DEFAULT (3);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_lms_activities_quiz_attempts' AND parent_object_id = OBJECT_ID(N'dbo.lms_activities'))
    ALTER TABLE dbo.lms_activities ADD CONSTRAINT CK_lms_activities_quiz_attempts
        CHECK (quiz_max_attempts BETWEEN 1 AND 10);
DECLARE @oldActivityConstraint SYSNAME;
DECLARE @dropActivityConstraint NVARCHAR(MAX);
WHILE 1 = 1
BEGIN
    SET @oldActivityConstraint = NULL;
    SELECT TOP (1) @oldActivityConstraint = name
    FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.lms_activities')
        AND name <> N'CK_lms_activities_type'
        AND (definition LIKE N'%page%' OR definition LIKE N'%url%');
    IF @oldActivityConstraint IS NULL BREAK;
    SET @dropActivityConstraint = N'ALTER TABLE dbo.lms_activities DROP CONSTRAINT '
        + QUOTENAME(@oldActivityConstraint);
    EXEC sys.sp_executesql @dropActivityConstraint;
END;
IF EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_lms_activities_type' AND parent_object_id = OBJECT_ID(N'dbo.lms_activities')
        AND (definition NOT LIKE N'%legacy%' OR definition NOT LIKE N'%choice%' OR definition NOT LIKE N'%glossary%'))
    ALTER TABLE dbo.lms_activities DROP CONSTRAINT CK_lms_activities_type;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_lms_activities_type' AND parent_object_id = OBJECT_ID(N'dbo.lms_activities'))
    ALTER TABLE dbo.lms_activities ADD CONSTRAINT CK_lms_activities_type CHECK (
        (type = N'url' AND url IS NOT NULL) OR
        (type IN (N'page', N'assignment', N'quiz', N'forum', N'choice', N'glossary', N'legacy') AND url IS NULL));
IF OBJECT_ID(N'dbo.lms_submissions', N'U') IS NULL
    CREATE TABLE dbo.lms_submissions (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        content NVARCHAR(MAX) NOT NULL,
        submitted_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_lms_submissions_activity_user UNIQUE (activity_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_grades', N'U') IS NULL
    CREATE TABLE dbo.lms_grades (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        grader_id INT NOT NULL REFERENCES dbo.lms_users(id),
        grade DECIMAL(5,2) NOT NULL CHECK (grade BETWEEN 0 AND 100),
        feedback NVARCHAR(2000) NOT NULL DEFAULT N'',
        graded_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_lms_grades_activity_user UNIQUE (activity_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_messages', N'U') IS NULL
    CREATE TABLE dbo.lms_messages (
        id BIGINT IDENTITY(1,1) PRIMARY KEY,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        sender_id INT NOT NULL REFERENCES dbo.lms_users(id),
        recipient_id INT NOT NULL REFERENCES dbo.lms_users(id),
        body NVARCHAR(4000) NOT NULL,
        sent_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_files', N'U') IS NULL
    CREATE TABLE dbo.lms_files (
        id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id) ON DELETE CASCADE,
        uploader_id INT NULL REFERENCES dbo.lms_users(id),
        file_name NVARCHAR(255) NOT NULL,
        content_type NVARCHAR(255) NOT NULL,
        file_size BIGINT NOT NULL CHECK (file_size BETWEEN 0 AND 52428800),
        content VARBINARY(MAX) NOT NULL,
        source_key CHAR(64) NULL,
        source_file_id BIGINT NULL,
        component NVARCHAR(100) NULL,
        file_area NVARCHAR(50) NULL,
        item_id BIGINT NULL,
        area_path NVARCHAR(255) NOT NULL DEFAULT N'/',
        activity_id INT NULL,
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF COL_LENGTH(N'dbo.lms_files', N'source_key') IS NULL
    ALTER TABLE dbo.lms_files ADD source_key CHAR(64) NULL;
IF COL_LENGTH(N'dbo.lms_files', N'source_file_id') IS NULL
    ALTER TABLE dbo.lms_files ADD source_file_id BIGINT NULL;
IF COL_LENGTH(N'dbo.lms_files', N'component') IS NULL
    ALTER TABLE dbo.lms_files ADD component NVARCHAR(100) NULL;
IF COL_LENGTH(N'dbo.lms_files', N'file_area') IS NULL
    ALTER TABLE dbo.lms_files ADD file_area NVARCHAR(50) NULL;
IF COL_LENGTH(N'dbo.lms_files', N'item_id') IS NULL
    ALTER TABLE dbo.lms_files ADD item_id BIGINT NULL;
IF COL_LENGTH(N'dbo.lms_files', N'area_path') IS NULL
    ALTER TABLE dbo.lms_files ADD area_path NVARCHAR(255) NOT NULL
        CONSTRAINT DF_lms_files_area_path DEFAULT N'/';
IF COL_LENGTH(N'dbo.lms_files', N'activity_id') IS NULL
    ALTER TABLE dbo.lms_files ADD activity_id INT NULL;
IF EXISTS (SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.lms_files') AND name = N'uploader_id' AND is_nullable = 0)
    ALTER TABLE dbo.lms_files ALTER COLUMN uploader_id INT NULL;
DECLARE @oldFileSizeConstraint SYSNAME;
DECLARE @dropFileSizeConstraint NVARCHAR(MAX);
WHILE 1 = 1
BEGIN
    SET @oldFileSizeConstraint = NULL;
    SELECT TOP (1) @oldFileSizeConstraint = name
    FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.lms_files')
        AND definition LIKE N'%file_size%';
    IF @oldFileSizeConstraint IS NULL BREAK;
    SET @dropFileSizeConstraint = N'ALTER TABLE dbo.lms_files DROP CONSTRAINT '
        + QUOTENAME(@oldFileSizeConstraint);
    EXEC sys.sp_executesql @dropFileSizeConstraint;
END;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_lms_files_file_size' AND parent_object_id = OBJECT_ID(N'dbo.lms_files'))
    ALTER TABLE dbo.lms_files ADD CONSTRAINT CK_lms_files_file_size
        CHECK (file_size BETWEEN 0 AND 52428800);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_files') AND name = N'IX_lms_files_moodle_source')
    CREATE UNIQUE INDEX IX_lms_files_moodle_source ON dbo.lms_files (source_key, source_file_id)
        WHERE source_key IS NOT NULL AND source_file_id IS NOT NULL;
IF OBJECT_ID(N'dbo.lms_moodle_private_files', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_private_files (
        id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        owner_user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        file_name NVARCHAR(255) NOT NULL,
        content_type NVARCHAR(100) NOT NULL,
        file_size BIGINT NOT NULL CHECK (file_size BETWEEN 0 AND 52428800),
        content VARBINARY(MAX) NOT NULL,
        source_key CHAR(64) NOT NULL,
        source_file_id BIGINT NOT NULL,
        component NVARCHAR(100) NOT NULL,
        file_area NVARCHAR(50) NOT NULL,
        item_id BIGINT NOT NULL,
        area_path NVARCHAR(255) NOT NULL,
        created_at DATETIME2 NOT NULL,
        CONSTRAINT UQ_lms_moodle_private_files_source UNIQUE (source_key, source_file_id)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_private_files') AND name = N'IX_lms_moodle_private_files_owner')
    CREATE INDEX IX_lms_moodle_private_files_owner
        ON dbo.lms_moodle_private_files (owner_user_id, created_at);
IF OBJECT_ID(N'dbo.lms_moodle_import_map', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_import_map (
        source_key CHAR(64) NOT NULL,
        entity_type NVARCHAR(20) NOT NULL,
        source_id BIGINT NOT NULL,
        target_id INT NOT NULL,
        CONSTRAINT PK_lms_moodle_import_map PRIMARY KEY (source_key, entity_type, source_id)
    );
IF OBJECT_ID(N'dbo.lms_quiz_questions', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_questions (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        prompt NVARCHAR(2000) NOT NULL,
        question_type NVARCHAR(20) NOT NULL CHECK (
            question_type IN (N'single_choice', N'multiple_choice', N'true_false', N'short_answer')),
        options_json NVARCHAR(MAX) NOT NULL CHECK (ISJSON(options_json) = 1),
        correct_option_indexes_json NVARCHAR(1000) NOT NULL CHECK (ISJSON(correct_option_indexes_json) = 1),
        correct_answer NVARCHAR(1000) NULL,
        points DECIMAL(6,2) NOT NULL CHECK (points BETWEEN 0.01 AND 100),
        position INT NOT NULL CHECK (position BETWEEN 0 AND 9999),
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_lms_quiz_questions_activity_position UNIQUE (activity_id, position)
    );
IF OBJECT_ID(N'dbo.lms_quiz_attempts', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_attempts (
        id BIGINT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        attempt_number TINYINT NOT NULL CHECK (attempt_number BETWEEN 1 AND 10),
        grade DECIMAL(5,2) NULL CHECK (grade BETWEEN 0 AND 100),
        started_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        submitted_at DATETIME2 NULL,
        CONSTRAINT UQ_lms_quiz_attempts_activity_user_number UNIQUE (activity_id, user_id, attempt_number)
    );
IF OBJECT_ID(N'dbo.lms_quiz_responses', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_responses (
        attempt_id BIGINT NOT NULL REFERENCES dbo.lms_quiz_attempts(id) ON DELETE CASCADE,
        question_id INT NOT NULL,
        answer_json NVARCHAR(MAX) NOT NULL CHECK (ISJSON(answer_json) = 1),
        CONSTRAINT PK_lms_quiz_responses PRIMARY KEY (attempt_id, question_id)
    );
IF OBJECT_ID(N'dbo.lms_forum_discussions', N'U') IS NULL
    CREATE TABLE dbo.lms_forum_discussions (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        title NVARCHAR(255) NOT NULL,
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_forum_posts', N'U') IS NULL
    CREATE TABLE dbo.lms_forum_posts (
        id INT IDENTITY(1,1) PRIMARY KEY,
        discussion_id INT NOT NULL REFERENCES dbo.lms_forum_discussions(id) ON DELETE CASCADE,
        parent_post_id INT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        body NVARCHAR(MAX) NOT NULL,
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_choice_options', N'U') IS NULL
    CREATE TABLE dbo.lms_choice_options (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        option_text NVARCHAR(255) NOT NULL,
        position INT NOT NULL CHECK (position BETWEEN 0 AND 19),
        CONSTRAINT UQ_lms_choice_options_activity_position UNIQUE (activity_id, position)
    );
IF OBJECT_ID(N'dbo.lms_choice_responses', N'U') IS NULL
    CREATE TABLE dbo.lms_choice_responses (
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        option_id INT NOT NULL,
        submitted_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_choice_responses PRIMARY KEY (activity_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_glossary_entries', N'U') IS NULL
    CREATE TABLE dbo.lms_glossary_entries (
        id INT IDENTITY(1,1) PRIMARY KEY,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        concept NVARCHAR(255) NOT NULL,
        definition NVARCHAR(MAX) NOT NULL,
        created_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'dbo.lms_moodle_groups', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_groups (
        source_key CHAR(64) NOT NULL,
        source_group_id BIGINT NOT NULL,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id),
        name NVARCHAR(254) NOT NULL,
        description NVARCHAR(MAX) NOT NULL DEFAULT N'',
        CONSTRAINT PK_lms_moodle_groups PRIMARY KEY (source_key, source_group_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_group_members', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_group_members (
        source_key CHAR(64) NOT NULL,
        source_group_id BIGINT NOT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        CONSTRAINT PK_lms_moodle_group_members PRIMARY KEY (source_key, source_group_id, user_id),
        CONSTRAINT FK_lms_moodle_group_members_group FOREIGN KEY (source_key, source_group_id)
            REFERENCES dbo.lms_moodle_groups(source_key, source_group_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_groupings', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_groupings (
        source_key CHAR(64) NOT NULL,
        source_grouping_id BIGINT NOT NULL,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id),
        name NVARCHAR(254) NOT NULL,
        CONSTRAINT PK_lms_moodle_groupings PRIMARY KEY (source_key, source_grouping_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_grouping_groups', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_grouping_groups (
        source_key CHAR(64) NOT NULL,
        source_grouping_id BIGINT NOT NULL,
        source_group_id BIGINT NOT NULL,
        CONSTRAINT PK_lms_moodle_grouping_groups PRIMARY KEY
            (source_key, source_grouping_id, source_group_id),
        CONSTRAINT FK_lms_moodle_grouping_groups_grouping FOREIGN KEY (source_key, source_grouping_id)
            REFERENCES dbo.lms_moodle_groupings(source_key, source_grouping_id) ON DELETE CASCADE,
        CONSTRAINT FK_lms_moodle_grouping_groups_group FOREIGN KEY (source_key, source_group_id)
            REFERENCES dbo.lms_moodle_groups(source_key, source_group_id) ON DELETE CASCADE
    );
IF OBJECT_ID(N'dbo.lms_moodle_completions', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_completions (
        source_key CHAR(64) NOT NULL,
        source_course_id BIGINT NOT NULL,
        source_user_id BIGINT NOT NULL,
        source_activity_id BIGINT NOT NULL DEFAULT (0),
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id),
        activity_id INT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        completion_state TINYINT NOT NULL CHECK (completion_state BETWEEN 0 AND 3),
        time_modified DATETIME2 NOT NULL,
        time_completed DATETIME2 NULL,
        CONSTRAINT PK_lms_moodle_completions PRIMARY KEY
            (source_key, source_course_id, source_user_id, source_activity_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_grades', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_grades (
        source_key CHAR(64) NOT NULL,
        source_grade_id BIGINT NOT NULL,
        source_item_id BIGINT NULL,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id),
        activity_id INT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        item_type NVARCHAR(30) NOT NULL,
        item_module NVARCHAR(30) NULL,
        item_name NVARCHAR(1333) NULL,
        raw_grade DECIMAL(18,5) NULL,
        raw_grade_min DECIMAL(18,5) NOT NULL,
        raw_grade_max DECIMAL(18,5) NOT NULL,
        final_grade DECIMAL(18,5) NULL,
        feedback NVARCHAR(MAX) NOT NULL DEFAULT N'',
        time_modified DATETIME2 NOT NULL,
        grade_hidden BIGINT NOT NULL DEFAULT (0),
        item_hidden BIGINT NOT NULL DEFAULT (0),
        CONSTRAINT PK_lms_moodle_grades PRIMARY KEY (source_key, source_grade_id)
    );
IF COL_LENGTH(N'dbo.lms_moodle_grades', N'grade_hidden') IS NULL
    ALTER TABLE dbo.lms_moodle_grades ADD grade_hidden BIGINT NOT NULL
        CONSTRAINT DF_lms_moodle_grades_grade_hidden DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_moodle_grades', N'item_hidden') IS NULL
    ALTER TABLE dbo.lms_moodle_grades ADD item_hidden BIGINT NOT NULL
        CONSTRAINT DF_lms_moodle_grades_item_hidden DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_moodle_grades', N'source_item_id') IS NULL
    ALTER TABLE dbo.lms_moodle_grades ADD source_item_id BIGINT NULL;
IF OBJECT_ID(N'dbo.lms_moodle_messages', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_messages (
        source_key CHAR(64) NOT NULL,
        source_message_id BIGINT NOT NULL,
        conversation_source_id BIGINT NOT NULL,
        sender_id INT NOT NULL REFERENCES dbo.lms_users(id),
        subject NVARCHAR(1000) NOT NULL DEFAULT N'',
        body NVARCHAR(MAX) NOT NULL,
        sent_at DATETIME2 NOT NULL,
        CONSTRAINT PK_lms_moodle_messages PRIMARY KEY (source_key, source_message_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_message_participants', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_message_participants (
        source_key CHAR(64) NOT NULL,
        conversation_source_id BIGINT NOT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        joined_at DATETIME2 NOT NULL,
        CONSTRAINT PK_lms_moodle_message_participants
            PRIMARY KEY (source_key, conversation_source_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_message_deletions', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_message_deletions (
        source_key CHAR(64) NOT NULL,
        source_message_id BIGINT NOT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        CONSTRAINT PK_lms_moodle_message_deletions
            PRIMARY KEY (source_key, source_message_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_message_reads', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_message_reads (
        source_key CHAR(64) NOT NULL,
        source_message_id BIGINT NOT NULL,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        read_at DATETIME2 NOT NULL,
        CONSTRAINT PK_lms_moodle_message_reads
            PRIMARY KEY (source_key, source_message_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_notifications', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_notifications (
        source_key CHAR(64) NOT NULL,
        source_notification_id BIGINT NOT NULL,
        recipient_id INT NOT NULL REFERENCES dbo.lms_users(id),
        sender_id INT NULL REFERENCES dbo.lms_users(id),
        subject NVARCHAR(1000) NOT NULL,
        body NVARCHAR(MAX) NOT NULL,
        component NVARCHAR(100) NOT NULL,
        event_type NVARCHAR(100) NOT NULL,
        context_url_name NVARCHAR(255) NOT NULL,
        sent_at DATETIME2 NOT NULL,
        read_at DATETIME2 NULL,
        CONSTRAINT PK_lms_moodle_notifications PRIMARY KEY (source_key, source_notification_id)
    );
IF COL_LENGTH(N'dbo.lms_moodle_message_participants', N'joined_at') IS NULL
    ALTER TABLE dbo.lms_moodle_message_participants ADD joined_at DATETIME2 NOT NULL
        CONSTRAINT DF_lms_moodle_message_participants_joined_at DEFAULT '19700101';
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_groups') AND name = N'IX_lms_moodle_groups_course')
    CREATE INDEX IX_lms_moodle_groups_course ON dbo.lms_moodle_groups (course_id, name);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_completions') AND name = N'IX_lms_moodle_completions_course_user')
    CREATE INDEX IX_lms_moodle_completions_course_user
        ON dbo.lms_moodle_completions (course_id, user_id, activity_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_grades') AND name = N'IX_lms_moodle_grades_course_user')
    CREATE INDEX IX_lms_moodle_grades_course_user ON dbo.lms_moodle_grades (course_id, user_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_messages') AND name = N'IX_lms_moodle_messages_conversation')
    CREATE INDEX IX_lms_moodle_messages_conversation
        ON dbo.lms_moodle_messages (source_key, conversation_source_id, sent_at, source_message_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_message_participants') AND name = N'IX_lms_moodle_message_participants_user')
    CREATE INDEX IX_lms_moodle_message_participants_user
        ON dbo.lms_moodle_message_participants (user_id, source_key, conversation_source_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_message_deletions') AND name = N'IX_lms_moodle_message_deletions_user')
    CREATE INDEX IX_lms_moodle_message_deletions_user
        ON dbo.lms_moodle_message_deletions (user_id, source_key, source_message_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_message_reads') AND name = N'IX_lms_moodle_message_reads_user')
    CREATE INDEX IX_lms_moodle_message_reads_user
        ON dbo.lms_moodle_message_reads (user_id, source_key, source_message_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_notifications') AND name = N'IX_lms_moodle_notifications_recipient')
    CREATE INDEX IX_lms_moodle_notifications_recipient
        ON dbo.lms_moodle_notifications (recipient_id, sent_at DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_quiz_attempts') AND name = N'IX_lms_quiz_attempts_activity_user')
    CREATE INDEX IX_lms_quiz_attempts_activity_user
        ON dbo.lms_quiz_attempts (activity_id, user_id, attempt_number DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_forum_discussions') AND name = N'IX_lms_forum_discussions_activity')
    CREATE INDEX IX_lms_forum_discussions_activity
        ON dbo.lms_forum_discussions (activity_id, created_at DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_forum_posts') AND name = N'IX_lms_forum_posts_discussion')
    CREATE INDEX IX_lms_forum_posts_discussion
        ON dbo.lms_forum_posts (discussion_id, created_at, id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_glossary_entries') AND name = N'IX_lms_glossary_entries_activity_concept')
    CREATE INDEX IX_lms_glossary_entries_activity_concept
        ON dbo.lms_glossary_entries (activity_id, concept);
