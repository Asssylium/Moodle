SET QUOTED_IDENTIFIER ON;

IF COL_LENGTH(N'dbo.lms_activities', N'quiz_time_limit_seconds') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_time_limit_seconds INT NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_open_at') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_open_at DATETIME2 NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_close_at') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_close_at DATETIME2 NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_shuffle_questions') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_shuffle_questions BIT NOT NULL
        CONSTRAINT DF_lms_activities_quiz_shuffle_questions DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_shuffle_answers') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_shuffle_answers BIT NOT NULL
        CONSTRAINT DF_lms_activities_quiz_shuffle_answers DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'quiz_penalty_fraction') IS NULL
    ALTER TABLE dbo.lms_activities ADD quiz_penalty_fraction DECIMAL(4,3) NOT NULL
        CONSTRAINT DF_lms_activities_quiz_penalty_fraction DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'choice_open_at') IS NULL
    ALTER TABLE dbo.lms_activities ADD choice_open_at DATETIME2 NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'choice_close_at') IS NULL
    ALTER TABLE dbo.lms_activities ADD choice_close_at DATETIME2 NULL;
IF COL_LENGTH(N'dbo.lms_activities', N'choice_allow_multiple') IS NULL
    ALTER TABLE dbo.lms_activities ADD choice_allow_multiple BIT NOT NULL
        CONSTRAINT DF_lms_activities_choice_allow_multiple DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_activities', N'choice_max_selections') IS NULL
    ALTER TABLE dbo.lms_activities ADD choice_max_selections TINYINT NOT NULL
        CONSTRAINT DF_lms_activities_choice_max_selections DEFAULT (1);
IF COL_LENGTH(N'dbo.lms_activities', N'glossary_requires_approval') IS NULL
    ALTER TABLE dbo.lms_activities ADD glossary_requires_approval BIT NOT NULL
        CONSTRAINT DF_lms_activities_glossary_requires_approval DEFAULT (0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.lms_activities') AND name = N'CK_lms_activities_quiz_settings')
    ALTER TABLE dbo.lms_activities ADD CONSTRAINT CK_lms_activities_quiz_settings CHECK (
        (quiz_time_limit_seconds IS NULL OR quiz_time_limit_seconds BETWEEN 1 AND 86400) AND
        (quiz_open_at IS NULL OR quiz_close_at IS NULL OR quiz_open_at < quiz_close_at) AND
        quiz_penalty_fraction BETWEEN 0 AND 1 AND choice_max_selections BETWEEN 1 AND 20 AND
        (choice_open_at IS NULL OR choice_close_at IS NULL OR choice_open_at < choice_close_at));

IF COL_LENGTH(N'dbo.lms_quiz_attempts', N'question_order_json') IS NULL
    ALTER TABLE dbo.lms_quiz_attempts ADD question_order_json NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.lms_quiz_attempts', N'option_orders_json') IS NULL
    ALTER TABLE dbo.lms_quiz_attempts ADD option_orders_json NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.lms_quiz_attempts', N'is_timed_out') IS NULL
    ALTER TABLE dbo.lms_quiz_attempts ADD is_timed_out BIT NOT NULL
        CONSTRAINT DF_lms_quiz_attempts_is_timed_out DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_quiz_attempts', N'raw_grade') IS NULL
    ALTER TABLE dbo.lms_quiz_attempts ADD raw_grade DECIMAL(5,2) NULL
        CONSTRAINT CK_lms_quiz_attempts_raw_grade CHECK (raw_grade BETWEEN 0 AND 100);

DECLARE @questionCheck SYSNAME;
DECLARE @dropQuestionCheck NVARCHAR(MAX);
WHILE 1 = 1
BEGIN
    SET @questionCheck = NULL;
    SELECT TOP (1) @questionCheck = name
    FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.lms_quiz_questions')
        AND definition LIKE N'%short_answer%';
    IF @questionCheck IS NULL BREAK;
    SET @dropQuestionCheck = N'ALTER TABLE dbo.lms_quiz_questions DROP CONSTRAINT ' + QUOTENAME(@questionCheck);
    EXEC sys.sp_executesql @dropQuestionCheck;
END;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.lms_quiz_questions') AND name = N'CK_lms_quiz_questions_type')
    ALTER TABLE dbo.lms_quiz_questions ADD CONSTRAINT CK_lms_quiz_questions_type CHECK (
        question_type IN (N'single_choice', N'multiple_choice', N'true_false', N'short_answer', N'essay'));

IF OBJECT_ID(N'dbo.lms_quiz_manual_grades', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_manual_grades (
        attempt_id BIGINT NOT NULL REFERENCES dbo.lms_quiz_attempts(id) ON DELETE CASCADE,
        question_id INT NOT NULL REFERENCES dbo.lms_quiz_questions(id),
        grader_id INT NOT NULL REFERENCES dbo.lms_users(id),
        awarded_points DECIMAL(6,2) NOT NULL CHECK (awarded_points BETWEEN 0 AND 100),
        feedback NVARCHAR(4000) NOT NULL DEFAULT N'',
        graded_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_quiz_manual_grades PRIMARY KEY (attempt_id, question_id)
    );

IF COL_LENGTH(N'dbo.lms_forum_discussions', N'is_locked') IS NULL
    ALTER TABLE dbo.lms_forum_discussions ADD is_locked BIT NOT NULL
        CONSTRAINT DF_lms_forum_discussions_is_locked DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_forum_posts', N'is_hidden') IS NULL
    ALTER TABLE dbo.lms_forum_posts ADD is_hidden BIT NOT NULL
        CONSTRAINT DF_lms_forum_posts_is_hidden DEFAULT (0);
IF COL_LENGTH(N'dbo.lms_forum_posts', N'moderated_by') IS NULL
    ALTER TABLE dbo.lms_forum_posts ADD moderated_by INT NULL REFERENCES dbo.lms_users(id);
IF COL_LENGTH(N'dbo.lms_forum_posts', N'moderated_at') IS NULL
    ALTER TABLE dbo.lms_forum_posts ADD moderated_at DATETIME2 NULL;
IF COL_LENGTH(N'dbo.lms_forum_posts', N'moderation_reason') IS NULL
    ALTER TABLE dbo.lms_forum_posts ADD moderation_reason NVARCHAR(1000) NULL;
IF OBJECT_ID(N'dbo.lms_forum_attachments', N'U') IS NULL
    CREATE TABLE dbo.lms_forum_attachments (
        id INT IDENTITY(1,1) PRIMARY KEY,
        post_id INT NOT NULL REFERENCES dbo.lms_forum_posts(id) ON DELETE CASCADE,
        file_name NVARCHAR(255) NOT NULL,
        content_type NVARCHAR(100) NOT NULL,
        file_size BIGINT NOT NULL CHECK (file_size BETWEEN 1 AND 10485760),
        content VARBINARY(MAX) NOT NULL,
        uploaded_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_forum_attachments') AND name = N'IX_lms_forum_attachments_post')
    CREATE INDEX IX_lms_forum_attachments_post ON dbo.lms_forum_attachments (post_id, id);

IF OBJECT_ID(N'dbo.lms_choice_response_options', N'U') IS NULL
    CREATE TABLE dbo.lms_choice_response_options (
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        option_id INT NOT NULL REFERENCES dbo.lms_choice_options(id),
        submitted_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_choice_response_options PRIMARY KEY (activity_id, user_id, option_id)
    );
IF OBJECT_ID(N'dbo.lms_choice_responses', N'U') IS NOT NULL
    INSERT INTO dbo.lms_choice_response_options (activity_id, user_id, option_id, submitted_at)
    SELECT old.activity_id, old.user_id, old.option_id, old.submitted_at
    FROM dbo.lms_choice_responses old
    JOIN dbo.lms_choice_options optionRow
      ON optionRow.activity_id = old.activity_id AND optionRow.id = old.option_id
    WHERE NOT EXISTS (SELECT 1 FROM dbo.lms_choice_response_options currentResponse
        WHERE currentResponse.activity_id = old.activity_id AND currentResponse.user_id = old.user_id
            AND currentResponse.option_id = old.option_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_choice_response_options') AND name = N'IX_lms_choice_response_options_activity')
    CREATE INDEX IX_lms_choice_response_options_activity
        ON dbo.lms_choice_response_options (activity_id, option_id, user_id);

IF COL_LENGTH(N'dbo.lms_glossary_entries', N'is_approved') IS NULL
    ALTER TABLE dbo.lms_glossary_entries ADD is_approved BIT NOT NULL
        CONSTRAINT DF_lms_glossary_entries_is_approved DEFAULT (1);
IF COL_LENGTH(N'dbo.lms_glossary_entries', N'approved_by') IS NULL
    ALTER TABLE dbo.lms_glossary_entries ADD approved_by INT NULL REFERENCES dbo.lms_users(id);
IF COL_LENGTH(N'dbo.lms_glossary_entries', N'approved_at') IS NULL
    ALTER TABLE dbo.lms_glossary_entries ADD approved_at DATETIME2 NULL;
IF OBJECT_ID(N'dbo.lms_glossary_aliases', N'U') IS NULL
    CREATE TABLE dbo.lms_glossary_aliases (
        id INT IDENTITY(1,1) PRIMARY KEY,
        entry_id INT NOT NULL REFERENCES dbo.lms_glossary_entries(id) ON DELETE CASCADE,
        alias NVARCHAR(255) NOT NULL,
        CONSTRAINT UQ_lms_glossary_aliases_entry_alias UNIQUE (entry_id, alias)
    );
IF OBJECT_ID(N'dbo.lms_glossary_ratings', N'U') IS NULL
    CREATE TABLE dbo.lms_glossary_ratings (
        entry_id INT NOT NULL REFERENCES dbo.lms_glossary_entries(id) ON DELETE CASCADE,
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        rating TINYINT NOT NULL CHECK (rating BETWEEN 1 AND 5),
        rated_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_lms_glossary_ratings PRIMARY KEY (entry_id, user_id)
    );

IF OBJECT_ID(N'dbo.lms_moodle_quiz_attempt_history', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_quiz_attempt_history (
        source_key CHAR(64) NOT NULL,
        source_attempt_id BIGINT NOT NULL,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id),
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        attempt_number SMALLINT NOT NULL CHECK (attempt_number BETWEEN 0 AND 255),
        state NVARCHAR(30) NOT NULL,
        grade DECIMAL(5,2) NULL CHECK (grade BETWEEN 0 AND 100),
        started_at DATETIME2 NOT NULL,
        finished_at DATETIME2 NULL,
        responses_json NVARCHAR(MAX) NOT NULL CHECK (ISJSON(responses_json) = 1),
        CONSTRAINT PK_lms_moodle_quiz_attempt_history PRIMARY KEY (source_key, source_attempt_id)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_quiz_attempt_history') AND name = N'IX_lms_moodle_quiz_attempt_history_activity')
    CREATE INDEX IX_lms_moodle_quiz_attempt_history_activity
        ON dbo.lms_moodle_quiz_attempt_history (activity_id, user_id, started_at);

IF OBJECT_ID(N'dbo.lms_moodle_forum_discussion_history', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_forum_discussion_history (
        source_key CHAR(64) NOT NULL,
        source_discussion_id BIGINT NOT NULL,
        activity_id INT NOT NULL REFERENCES dbo.lms_activities(id),
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        title NVARCHAR(255) NOT NULL,
        created_at DATETIME2 NOT NULL,
        posts_json NVARCHAR(MAX) NOT NULL CHECK (ISJSON(posts_json) = 1),
        CONSTRAINT PK_lms_moodle_forum_discussion_history PRIMARY KEY (source_key, source_discussion_id)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.lms_moodle_forum_discussion_history') AND name = N'IX_lms_moodle_forum_discussion_history_activity')
    CREATE INDEX IX_lms_moodle_forum_discussion_history_activity
        ON dbo.lms_moodle_forum_discussion_history (activity_id, user_id, created_at);

IF OBJECT_ID(N'dbo.lms_moodle_enrolment_map', N'U') IS NULL
    CREATE TABLE dbo.lms_moodle_enrolment_map (
        source_key CHAR(64) NOT NULL,
        source_course_id BIGINT NOT NULL,
        source_user_id BIGINT NOT NULL,
        course_id INT NOT NULL REFERENCES dbo.lms_courses(id),
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        CONSTRAINT PK_lms_moodle_enrolment_map
            PRIMARY KEY (source_key, source_course_id, source_user_id)
    );
IF OBJECT_ID(N'dbo.lms_moodle_import_map', N'U') IS NOT NULL
    INSERT INTO dbo.lms_moodle_enrolment_map
        (source_key, source_course_id, source_user_id, course_id, user_id)
    SELECT courseMap.source_key, courseMap.source_id, userMap.source_id, enrolment.course_id, enrolment.user_id
    FROM dbo.lms_enrolments enrolment
    JOIN dbo.lms_moodle_import_map courseMap
      ON courseMap.target_id = enrolment.course_id AND courseMap.entity_type = N'course'
    JOIN dbo.lms_moodle_import_map userMap
      ON userMap.target_id = enrolment.user_id AND userMap.entity_type = N'user'
        AND userMap.source_key = courseMap.source_key
    WHERE NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_enrolment_map mapped
        WHERE mapped.source_key = courseMap.source_key
            AND mapped.source_course_id = courseMap.source_id AND mapped.source_user_id = userMap.source_id);
