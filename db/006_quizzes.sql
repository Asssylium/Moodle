-- Fresh-install single-answer multiple-choice quizzes. Run after 003.
IF OBJECT_ID(N'dbo.lms_quizzes', N'U') IS NULL
    CREATE TABLE dbo.lms_quizzes (
        id INT IDENTITY(1,1) PRIMARY KEY,
        section_id INT NOT NULL REFERENCES dbo.lms_sections(id) ON DELETE CASCADE,
        title NVARCHAR(255) NOT NULL,
        is_published BIT NOT NULL DEFAULT 0
    );
IF OBJECT_ID(N'dbo.lms_quiz_questions', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_questions (
        id INT IDENTITY(1,1) PRIMARY KEY,
        quiz_id INT NOT NULL REFERENCES dbo.lms_quizzes(id) ON DELETE CASCADE,
        prompt NVARCHAR(2000) NOT NULL,
        points DECIMAL(6,2) NOT NULL CHECK (points > 0 AND points <= 1000)
    );
IF OBJECT_ID(N'dbo.lms_quiz_options', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_options (
        id INT IDENTITY(1,1) PRIMARY KEY,
        question_id INT NOT NULL REFERENCES dbo.lms_quiz_questions(id) ON DELETE CASCADE,
        label NVARCHAR(1000) NOT NULL,
        is_correct BIT NOT NULL
    );
IF OBJECT_ID(N'dbo.lms_quiz_attempts', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_attempts (
        id INT IDENTITY(1,1) PRIMARY KEY,
        quiz_id INT NOT NULL REFERENCES dbo.lms_quizzes(id),
        user_id INT NOT NULL REFERENCES dbo.lms_users(id),
        score DECIMAL(8,2) NOT NULL,
        max_score DECIMAL(8,2) NOT NULL,
        submitted_at DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_lms_quiz_attempt UNIQUE (quiz_id, user_id)
    );
IF OBJECT_ID(N'dbo.lms_quiz_answers', N'U') IS NULL
    CREATE TABLE dbo.lms_quiz_answers (
        attempt_id INT NOT NULL REFERENCES dbo.lms_quiz_attempts(id) ON DELETE CASCADE,
        question_id INT NOT NULL REFERENCES dbo.lms_quiz_questions(id),
        option_id INT NOT NULL REFERENCES dbo.lms_quiz_options(id),
        CONSTRAINT PK_lms_quiz_answers PRIMARY KEY (attempt_id, question_id)
    );
