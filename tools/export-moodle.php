<?php
define('CLI_SCRIPT', true);

$moodleroot = $argv[1] ?? '';
$outputpath = $argv[2] ?? '';
if (!is_dir($moodleroot) || !is_file($moodleroot . DIRECTORY_SEPARATOR . 'config.php') || $outputpath === '') {
    fwrite(STDERR, "Usage: php export-moodle.php <moodle-root> <output-json>\n");
    exit(2);
}

require $moodleroot . DIRECTORY_SEPARATOR . 'config.php';

$users = [];
foreach ($DB->get_records_select('user', "id > 1 AND deleted = 0 AND email <> ''",
    null, 'id', 'id,email,firstname,lastname,suspended') as $user) {
    $users[] = [
        'id' => (int)$user->id,
        'email' => $user->email,
        'displayName' => mb_substr(trim($user->firstname . ' ' . $user->lastname) ?: $user->email, 0, 200, 'UTF-8'),
        'suspended' => (bool)$user->suspended,
    ];
}
$userids = array_fill_keys(array_column($users, 'id'), true);

$teacherroles = [];
foreach ($DB->get_records_sql(
    "SELECT ra.id AS assignmentid, ra.userid, ctx.instanceid AS courseid
       FROM {role_assignments} ra
       JOIN {context} ctx ON ctx.id = ra.contextid AND ctx.contextlevel = 50
       JOIN {role} r ON r.id = ra.roleid
      WHERE r.shortname IN ('editingteacher', 'teacher')"
) as $assignment) {
    $teacherroles[$assignment->courseid . ':' . $assignment->userid] = true;
}

$modulemap = ['page' => 'page', 'url' => 'url', 'assign' => 'assignment', 'quiz' => 'quiz', 'forum' => 'forum'];
$unsupportedmodules = [];
$courses = [];
$files = [];
$grades = [];
$messages = [];
$notifications = [];
$groups = [];
$groupings = [];
$completions = [];
$quizattempts = [];
$forumdiscussions = [];
$skippedfiles = 0;
$skippedhistoryrecords = 0;
$filebytes = 0;
$maxfilebytes = 10 * 1024 * 1024;
$maxexportfilebytes = 50 * 1024 * 1024;
$maxfiles = 100000;
$fs = get_file_storage();
function moodle_export_text($html, $limit) {
    return mb_substr(html_to_text($html ?? ''), 0, $limit, 'UTF-8');
}

foreach ($DB->get_records_select('course', 'id > 1', null, 'id', 'id,fullname,summary,visible,groupmode') as $course) {
    $enrolments = [];
    foreach ($DB->get_records_sql(
        "SELECT ue.id AS enrolmentid, ue.userid, e.courseid
           FROM {user_enrolments} ue
           JOIN {enrol} e ON e.id = ue.enrolid
          WHERE e.courseid = :courseid AND ue.status = 0 AND e.status = 0",
        ['courseid' => $course->id]
    ) as $enrolment) {
        if (!isset($userids[$enrolment->userid])) {
            $skippedhistoryrecords++;
            continue;
        }
        $rolekey = $course->id . ':' . $enrolment->userid;
        $enrolments[] = [
            'userId' => (int)$enrolment->userid,
            'role' => isset($teacherroles[$rolekey]) ? 'teacher' : 'student',
        ];
    }

    $sections = [];
    $activityids = [];
    foreach ($DB->get_records_select('course_sections', 'course = :courseid', ['courseid' => $course->id],
        'section,id', 'id,course,section,name,summary,visible,availability') as $section) {
        $activities = [];
        foreach ($DB->get_records_sql(
            "SELECT cm.id AS activityid, cm.instance, cm.visible, cm.visibleoncoursepage, cm.groupmode,
                    cm.groupingid, cm.groupmembersonly,
                    cm.availability,
                    m.name AS modulename
               FROM {course_modules} cm
               JOIN {modules} m ON m.id = cm.module
               WHERE cm.course = :courseid AND cm.section = :sectionid
              ORDER BY cm.id",
            ['courseid' => $course->id, 'sectionid' => $section->id]
        ) as $module) {
            $supported = isset($modulemap[$module->modulename]);
            if (!$supported) {
                $unsupportedmodules[$module->modulename] = true;
            }
            if (!preg_match('/^[a-z][a-z0-9_]*$/D', $module->modulename)) {
                continue;
            }
            $record = $DB->get_record($module->modulename, ['id' => $module->instance]);
            if (!$record) {
                continue;
            }
            $content = $module->modulename === 'page' ? ($record->content ?? $record->intro ?? '') : ($record->intro ?? '');
            $url = $module->modulename === 'url' ? ($record->externalurl ?? null) : null;
            if ($module->modulename === 'url' && (!is_string($url) ||
                !preg_match('/^https?:\/\//i', $url) || strlen($url) > 2048)) {
                $unsupportedmodules['url-invalid'] = true;
                continue;
            }
            $activityids[(int)$module->activityid] = true;
            $activities[] = [
                'id' => (int)$module->activityid,
                'type' => $supported ? $modulemap[$module->modulename] : 'legacy',
                'title' => mb_substr($record->name ?: ucfirst($module->modulename), 0, 255, 'UTF-8'),
                'content' => moodle_export_text($content, 100000),
                'url' => $url,
                'sourcePlugin' => $supported ? null : $module->modulename,
                'visible' => (bool)$module->visible && (bool)$module->visibleoncoursepage,
                'groupMode' => (int)$module->groupmode,
                'groupMembersOnly' => !empty($module->groupmembersonly),
                'groupingId' => (int)$module->groupingid > 0 ? (int)$module->groupingid : null,
                'availability' => $module->availability,
            ];
        }
        $sections[] = [
            'id' => (int)$section->id,
            'number' => (int)$section->section,
            'name' => mb_substr($section->name ?: ($section->section == 0 ? 'General' : 'Section ' . $section->section), 0, 255, 'UTF-8'),
            'summary' => moodle_export_text($section->summary ?? '', 2000),
            'visible' => (bool)$section->visible,
            'availability' => $section->availability,
            'activities' => $activities,
        ];
    }

    foreach ($DB->get_records('groups', ['courseid' => $course->id], 'id') as $group) {
        $members = [];
        foreach ($DB->get_records('groups_members', ['groupid' => $group->id], 'userid', 'userid') as $member) {
            if (isset($userids[$member->userid])) {
                $members[] = (int)$member->userid;
            } else {
                $skippedhistoryrecords++;
            }
        }
        $groups[] = [
            'id' => (int)$group->id,
            'courseId' => (int)$course->id,
            'name' => mb_substr($group->name, 0, 254, 'UTF-8'),
            'description' => moodle_export_text($group->description ?? '', 10000),
            'memberUserIds' => $members,
        ];
    }
    foreach ($DB->get_records('groupings', ['courseid' => $course->id], 'id') as $grouping) {
        $groupids = [];
        foreach ($DB->get_records('groupings_groups', ['groupingid' => $grouping->id], 'groupid', 'groupid') as $link) {
            $group = $DB->get_record('groups', ['id' => $link->groupid, 'courseid' => $course->id], 'id');
            if ($group) {
                $groupids[] = (int)$group->id;
            }
        }
        $groupings[] = [
            'id' => (int)$grouping->id,
            'courseId' => (int)$course->id,
            'name' => mb_substr($grouping->name, 0, 254, 'UTF-8'),
            'groupIds' => $groupids,
        ];
    }

    foreach ($DB->get_records_sql(
        "SELECT qa.id, cm.id AS activityid, qa.userid, qa.attempt, qa.state, qa.timestart,
                qa.timefinish, qa.sumgrades, q.sumgrades AS quizsumgrades, qa.uniqueid
           FROM {quiz_attempts} qa
           JOIN {quiz} q ON q.id = qa.quiz
           JOIN {course_modules} cm ON cm.course = :courseid AND cm.instance = q.id
           JOIN {modules} m ON m.id = cm.module AND m.name = 'quiz'
          ORDER BY qa.id",
        ['courseid' => $course->id]
    ) as $attempt) {
        if (!isset($userids[$attempt->userid]) || !isset($activityids[$attempt->activityid])) {
            $skippedhistoryrecords++;
            continue;
        }
        if (count($quizattempts) >= 500000) {
            $skippedhistoryrecords++;
            continue;
        }
        $responses = [];
        foreach ($DB->get_records_sql(
            "SELECT attempt.slot, attempt.questionid, attempt.questionsummary, attempt.responsesummary,
                    attempt.maxmark, step.fraction
               FROM {question_attempts} attempt
               LEFT JOIN {question_attempt_steps} step
                 ON step.questionattemptid = attempt.id
                AND step.sequencenumber = (
                    SELECT MAX(latest.sequencenumber)
                      FROM {question_attempt_steps} latest
                     WHERE latest.questionattemptid = attempt.id)
              WHERE attempt.questionusageid = :usageid
              ORDER BY attempt.slot",
            ['usageid' => $attempt->uniqueid]
        ) as $response) {
            $maxpoints = (float)$response->maxmark;
            $responses[] = [
                'questionId' => (int)$response->questionid,
                'prompt' => mb_substr(html_to_text($response->questionsummary ?? ''), 0, 2000, 'UTF-8'),
                'answer' => mb_substr(html_to_text($response->responsesummary ?? ''), 0, 10000, 'UTF-8'),
                'maxPoints' => $maxpoints,
                'awardedPoints' => $response->fraction === null ? null :
                    round((float)$response->fraction * $maxpoints, 2),
            ];
        }
        $grade = $attempt->sumgrades === null || (float)$attempt->quizsumgrades <= 0 ? null :
            min(100, max(0, round(((float)$attempt->sumgrades / (float)$attempt->quizsumgrades) * 100, 2)));
        $quizattempts[] = [
            'id' => (int)$attempt->id,
            'courseId' => (int)$course->id,
            'activityId' => (int)$attempt->activityid,
            'userId' => (int)$attempt->userid,
            'attemptNumber' => (int)$attempt->attempt,
            'state' => mb_substr($attempt->state, 0, 30, 'UTF-8'),
            'startedAt' => (int)$attempt->timestart,
            'finishedAt' => empty($attempt->timefinish) ? null : (int)$attempt->timefinish,
            'grade' => $grade,
            'responses' => $responses,
        ];
    }

    $discussionRows = $DB->get_records_sql(
        "SELECT discussion.id AS discussionid, cm.id AS activityid, discussion.userid AS discussionuserid,
                discussion.name, post.id AS postid, post.parent,
                post.userid AS postuserid, post.message, post.created
           FROM {forum_discussions} discussion
           JOIN {forum} forum ON forum.id = discussion.forum
           JOIN {course_modules} cm ON cm.course = :courseid AND cm.instance = forum.id
           JOIN {modules} m ON m.id = cm.module AND m.name = 'forum'
           JOIN {forum_posts} post ON post.discussion = discussion.id
          ORDER BY discussion.id, post.created, post.id",
        ['courseid' => $course->id]
    );
    $courseDiscussions = [];
    foreach ($discussionRows as $row) {
        if (!isset($activityids[$row->activityid]) || !isset($userids[$row->discussionuserid]) ||
            !isset($userids[$row->postuserid])) {
            $skippedhistoryrecords++;
            continue;
        }
        if (!isset($courseDiscussions[$row->discussionid])) {
            $courseDiscussions[$row->discussionid] = [
                'id' => (int)$row->discussionid,
                'courseId' => (int)$course->id,
                'activityId' => (int)$row->activityid,
                'userId' => (int)$row->discussionuserid,
                'title' => mb_substr($row->name ?: 'Forum discussion', 0, 255, 'UTF-8'),
                'createdAt' => (int)$row->created,
                'posts' => [],
            ];
        }
        $courseDiscussions[$row->discussionid]['posts'][] = [
            'id' => (int)$row->postid,
            'parentPostId' => (int)$row->parent > 0 ? (int)$row->parent : null,
            'userId' => (int)$row->postuserid,
            'body' => mb_substr(html_to_text($row->message ?? ''), 0, 10000, 'UTF-8'),
            'createdAt' => (int)$row->created,
        ];
    }
    foreach ($courseDiscussions as $discussion) {
        $postids = array_fill_keys(array_column($discussion['posts'], 'id'), true);
        foreach ($discussion['posts'] as &$post) {
            if ($post['parentPostId'] !== null && !isset($postids[$post['parentPostId']])) {
                $post['parentPostId'] = null;
                $skippedhistoryrecords++;
            }
        }
        unset($post);
        if (count($forumdiscussions) >= 500000 || count($discussion['posts']) > 1000) {
            $skippedhistoryrecords++;
            continue;
        }
        $forumdiscussions[] = $discussion;
    }

    foreach ($DB->get_records('course_completions', ['course' => $course->id], 'id') as $completion) {
        if (!isset($userids[$completion->userid])) {
            $skippedhistoryrecords++;
            continue;
        }
        $completions[] = [
            'courseId' => (int)$course->id,
            'userId' => (int)$completion->userid,
            'activityId' => null,
            'state' => empty($completion->timecompleted) ? 0 : 1,
            'timeModified' => max((int)$completion->timeenrolled, (int)$completion->timestarted, (int)$completion->timecompleted),
            'timeCompleted' => $completion->timecompleted === null ? null : (int)$completion->timecompleted,
        ];
    }
    foreach ($DB->get_records_sql(
        "SELECT cmc.id, cmc.coursemoduleid, cmc.userid, cmc.completionstate, cmc.timemodified
           FROM {course_modules_completion} cmc
           JOIN {course_modules} cm ON cm.id = cmc.coursemoduleid
          WHERE cm.course = :courseid",
        ['courseid' => $course->id]
    ) as $completion) {
        if (!isset($userids[$completion->userid]) || !isset($activityids[$completion->coursemoduleid])) {
            $skippedhistoryrecords++;
            continue;
        }
        $completions[] = [
            'courseId' => (int)$course->id,
            'userId' => (int)$completion->userid,
            'activityId' => (int)$completion->coursemoduleid,
            'state' => (int)$completion->completionstate,
            'timeModified' => (int)$completion->timemodified,
            'timeCompleted' => null,
        ];
    }

    foreach ($DB->get_records_sql(
        "SELECT gg.id, gi.id AS gradeitemid, gg.userid, gg.rawgrade, gg.rawgrademin, gg.rawgrademax,
                gg.finalgrade, gg.feedback,
                gg.hidden AS gradehidden, gi.hidden AS itemhidden,
                COALESCE(gg.timemodified, gg.timecreated, 0) AS timemodified,
                gi.itemtype, gi.itemmodule, gi.itemname, cm.id AS activityid
           FROM {grade_grades} gg
           JOIN {grade_items} gi ON gi.id = gg.itemid
           LEFT JOIN {course_modules} cm ON gi.itemtype = 'mod' AND cm.course = gi.courseid
                AND cm.instance = gi.iteminstance
                AND EXISTS (SELECT 1 FROM {modules} m WHERE m.id = cm.module AND m.name = gi.itemmodule)
          WHERE gi.courseid = :courseid
          ORDER BY gg.id",
        ['courseid' => $course->id]
    ) as $grade) {
        if (!isset($userids[$grade->userid])) {
            $skippedhistoryrecords++;
            continue;
        }
        $grades[] = [
            'id' => (int)$grade->id,
            'sourceItemId' => (int)$grade->gradeitemid,
            'courseId' => (int)$course->id,
            'userId' => (int)$grade->userid,
            'activityId' => $grade->activityid === null || !isset($activityids[$grade->activityid])
                ? null : (int)$grade->activityid,
            'itemType' => mb_substr($grade->itemtype, 0, 30, 'UTF-8'),
            'itemModule' => $grade->itemmodule === null ? null : mb_substr($grade->itemmodule, 0, 30, 'UTF-8'),
            'itemName' => $grade->itemname === null ? null : mb_substr($grade->itemname, 0, 1333, 'UTF-8'),
            'rawGrade' => $grade->rawgrade === null ? null : (float)$grade->rawgrade,
            'rawGradeMin' => (float)$grade->rawgrademin,
            'rawGradeMax' => (float)$grade->rawgrademax,
            'finalGrade' => $grade->finalgrade === null ? null : (float)$grade->finalgrade,
            'gradeHidden' => (int)$grade->gradehidden,
            'itemHidden' => (int)$grade->itemhidden,
            'feedback' => mb_substr($grade->feedback ?? '', 0, 10000, 'UTF-8'),
            'timeModified' => (int)$grade->timemodified,
        ];
    }

    foreach ($DB->get_records_sql(
        "SELECT f.id, ctx.contextlevel, ctx.instanceid, cm.course AS modulecourseid, cm.id AS activityid,
                f.userid, f.component, f.filearea, f.itemid, f.filepath, f.filename, f.filesize,
                f.mimetype, f.timecreated, f.status
           FROM {files} f
           JOIN {context} ctx ON ctx.id = f.contextid
           LEFT JOIN {course_modules} cm ON ctx.contextlevel = 70 AND cm.id = ctx.instanceid
          WHERE f.filename <> '.' AND f.status = 0
            AND ((ctx.contextlevel = 50 AND ctx.instanceid = :courseid)
              OR (ctx.contextlevel = 70 AND cm.course = :courseid))
          ORDER BY f.id",
        ['courseid' => $course->id]
    ) as $fileRecord) {
        if (count($files) >= $maxfiles ||
            ($fileRecord->activityid !== null && !isset($activityids[$fileRecord->activityid])) ||
            $fileRecord->filesize < 0 || $fileRecord->filesize > $maxfilebytes ||
            $filebytes + $fileRecord->filesize > $maxexportfilebytes) {
            $skippedfiles++;
            continue;
        }
        $moodlefile = $fs->get_file_by_id($fileRecord->id);
        if (!$moodlefile || $moodlefile->is_directory()) {
            $skippedfiles++;
            continue;
        }
        $content = $moodlefile->get_content();
        if (strlen($content) !== (int)$fileRecord->filesize) {
            $skippedfiles++;
            continue;
        }
        $courseid = $fileRecord->contextlevel == 50 ? (int)$fileRecord->instanceid : (int)$fileRecord->modulecourseid;
        $files[] = [
            'id' => (int)$fileRecord->id,
            'courseId' => $courseid,
            'activityId' => $fileRecord->activityid === null ? null : (int)$fileRecord->activityid,
            'userId' => isset($userids[$fileRecord->userid]) ? (int)$fileRecord->userid : null,
            'component' => mb_substr($fileRecord->component, 0, 100, 'UTF-8'),
            'fileArea' => mb_substr($fileRecord->filearea, 0, 50, 'UTF-8'),
            'itemId' => (int)$fileRecord->itemid,
            'filePath' => mb_substr($fileRecord->filepath, 0, 255, 'UTF-8'),
            'fileName' => mb_substr($fileRecord->filename, 0, 255, 'UTF-8'),
            'contentType' => mb_substr($fileRecord->mimetype ?: 'application/octet-stream', 0, 100, 'UTF-8'),
            'contentBase64' => base64_encode($content),
            'timeCreated' => (int)$fileRecord->timecreated,
        ];
        $filebytes += strlen($content);
    }

    $courses[] = [
        'id' => (int)$course->id,
        'title' => mb_substr($course->fullname, 0, 255, 'UTF-8'),
        'summary' => moodle_export_text($course->summary ?? '', 2000),
        'visible' => (bool)$course->visible,
        'groupMode' => (int)$course->groupmode,
        'enrolments' => $enrolments,
        'sections' => $sections,
    ];
}

foreach ($DB->get_records_sql(
    "SELECT f.id, ctx.instanceid AS userid, f.component, f.filearea, f.itemid, f.filepath,
            f.filename, f.filesize, f.mimetype, f.timecreated
       FROM {files} f
       JOIN {context} ctx ON ctx.id = f.contextid
      WHERE ctx.contextlevel = 30 AND f.component = 'user' AND f.filearea = 'private'
        AND f.filename <> '.' AND f.status = 0
      ORDER BY f.id"
) as $fileRecord) {
    if (!isset($userids[$fileRecord->userid]) || count($files) >= $maxfiles ||
        $fileRecord->filesize < 0 || $fileRecord->filesize > $maxfilebytes ||
        $filebytes + $fileRecord->filesize > $maxexportfilebytes) {
        $skippedfiles++;
        continue;
    }
    $moodlefile = $fs->get_file_by_id($fileRecord->id);
    if (!$moodlefile || $moodlefile->is_directory()) {
        $skippedfiles++;
        continue;
    }
    $content = $moodlefile->get_content();
    if (strlen($content) !== (int)$fileRecord->filesize) {
        $skippedfiles++;
        continue;
    }
    $files[] = [
        'id' => (int)$fileRecord->id,
        'courseId' => null,
        'activityId' => null,
        'userId' => (int)$fileRecord->userid,
        'component' => mb_substr($fileRecord->component, 0, 100, 'UTF-8'),
        'fileArea' => mb_substr($fileRecord->filearea, 0, 50, 'UTF-8'),
        'itemId' => (int)$fileRecord->itemid,
        'filePath' => mb_substr($fileRecord->filepath, 0, 255, 'UTF-8'),
        'fileName' => mb_substr($fileRecord->filename, 0, 255, 'UTF-8'),
        'contentType' => mb_substr($fileRecord->mimetype ?: 'application/octet-stream', 0, 100, 'UTF-8'),
        'contentBase64' => base64_encode($content),
        'timeCreated' => (int)$fileRecord->timecreated,
        'isPrivate' => true,
    ];
    $filebytes += strlen($content);
}

$messageRows = $DB->get_records_sql(
    "SELECT member.id AS rowid, m.id AS messageid, m.conversationid, m.useridfrom, m.subject,
            COALESCE(NULLIF(m.fullmessage, ''), m.smallmessage, '') AS fullmessage, m.timecreated,
            member.userid AS participantid, member.timecreated AS participanttimecreated
       FROM {messages} m
       JOIN {message_conversation_members} member ON member.conversationid = m.conversationid
      ORDER BY m.id, member.userid"
);
$messageRecords = [];
$skippedmessageids = [];
foreach ($messageRows as $row) {
    if (!isset($userids[$row->useridfrom])) {
        if (!isset($skippedmessageids[$row->messageid])) {
            $skippedhistoryrecords++;
            $skippedmessageids[$row->messageid] = true;
        }
        continue;
    }
    if (!isset($messageRecords[$row->messageid])) {
        $messageRecords[$row->messageid] = [
            'id' => (int)$row->messageid,
            'conversationId' => (int)$row->conversationid,
            'senderId' => (int)$row->useridfrom,
            'participantIds' => [],
            'participants' => [],
            'subject' => mb_substr($row->subject ?? '', 0, 1000, 'UTF-8'),
            'body' => mb_substr($row->fullmessage ?? '', 0, 10000, 'UTF-8'),
            'timeCreated' => (int)$row->timecreated,
        ];
    }
    if (isset($userids[$row->participantid])) {
        $messageRecords[$row->messageid]['participantIds'][] = (int)$row->participantid;
        $messageRecords[$row->messageid]['participants'][(int)$row->participantid] = [
            'userId' => (int)$row->participantid,
            'timeCreated' => (int)$row->participanttimecreated,
        ];
    } else {
        $skippedhistoryrecords++;
    }
}
$deletedMessageRows = $DB->get_records_select('message_user_actions', 'action = :action',
    ['action' => \core_message\api::MESSAGE_ACTION_DELETED], 'messageid,userid', 'id,messageid,userid');
$deletedMessageUsers = [];
$incompleteDeletedMessages = [];
foreach ($deletedMessageRows as $action) {
    if (isset($userids[$action->userid])) {
        $deletedMessageUsers[$action->messageid][] = (int)$action->userid;
    } elseif (isset($messageRecords[$action->messageid])) {
        $incompleteDeletedMessages[$action->messageid] = true;
        $skippedhistoryrecords++;
    }
}
$readMessageRows = $DB->get_records_select('message_user_actions', 'action = :action',
    ['action' => \core_message\api::MESSAGE_ACTION_READ], 'messageid,userid', 'id,messageid,userid,timecreated');
$readMessageUsers = [];
$incompleteReadMessages = [];
foreach ($readMessageRows as $action) {
    if (isset($userids[$action->userid]) && isset($messageRecords[$action->messageid])) {
        $readMessageUsers[$action->messageid][(int)$action->userid] = [
            'userId' => (int)$action->userid,
            'timeCreated' => (int)$action->timecreated,
        ];
    } elseif (isset($messageRecords[$action->messageid])) {
        $incompleteReadMessages[$action->messageid] = true;
        $skippedhistoryrecords++;
    }
}
foreach ($messageRecords as $message) {
    if (!isset($message['participants'][$message['senderId']])) {
        $message['participants'][$message['senderId']] = [
            'userId' => $message['senderId'],
            'timeCreated' => $message['timeCreated'],
        ];
    }
    $message['participantIds'] = array_values(array_unique(array_merge(
        $message['participantIds'], [$message['senderId']]
    )));
    $message['participants'] = array_values($message['participants']);
    $message['deletedForUserIds'] = isset($incompleteDeletedMessages[$message['id']]) ? null :
        array_values(array_unique($deletedMessageUsers[$message['id']] ?? []));
    $message['readByUsers'] = isset($incompleteReadMessages[$message['id']]) ? null :
        array_values($readMessageUsers[$message['id']] ?? []);
    $messages[] = $message;
}

$maxnotifications = 10000;
$notificationcount = (int)$DB->count_records_sql(
    "SELECT COUNT(1)
       FROM {notifications} n
       JOIN {user} u ON u.id = n.useridto
      WHERE u.id > 1 AND u.deleted = 0 AND u.email <> ''"
);
$notificationRows = $DB->get_records_sql(
    "SELECT n.id, n.useridfrom, n.useridto, n.subject,
            COALESCE(NULLIF(n.fullmessage, ''), n.smallmessage, '') AS fullmessage,
            n.component, n.eventtype, n.contexturlname, n.timeread, n.timecreated
       FROM {notifications} n
       JOIN {user} u ON u.id = n.useridto
      WHERE u.id > 1 AND u.deleted = 0 AND u.email <> ''
      ORDER BY n.timecreated DESC, n.id DESC",
    [], 0, $maxnotifications
);
$skippedhistoryrecords += max(0, $notificationcount - count($notificationRows));
$notificationbytes = 0;
$maxnotificationbytes = 10 * 1024 * 1024;
foreach ($notificationRows as $notification) {
    $item = [
        'id' => (int)$notification->id,
        'recipientId' => (int)$notification->useridto,
        'senderId' => isset($userids[$notification->useridfrom]) ? (int)$notification->useridfrom : null,
        'subject' => mb_substr($notification->subject ?? '', 0, 1000, 'UTF-8'),
        'body' => moodle_export_text($notification->fullmessage ?? '', 5000),
        'component' => mb_substr($notification->component ?: 'core', 0, 100, 'UTF-8'),
        'eventType' => mb_substr($notification->eventtype ?: 'notification', 0, 100, 'UTF-8'),
        'contextUrlName' => mb_substr($notification->contexturlname ?? '', 0, 255, 'UTF-8'),
        'timeCreated' => (int)$notification->timecreated,
        'timeRead' => empty($notification->timeread) ? null : (int)$notification->timeread,
    ];
    $encoded = json_encode($item, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
    if ($encoded === false || $notificationbytes + strlen($encoded) > $maxnotificationbytes) {
        $skippedhistoryrecords++;
        continue;
    }
    $notifications[] = $item;
    $notificationbytes += strlen($encoded);
}

$package = [
    'sourceKey' => hash('sha256', strtolower($CFG->wwwroot)),
    'users' => $users,
    'courses' => $courses,
    'groups' => $groups,
    'groupings' => $groupings,
    'completions' => $completions,
    'grades' => $grades,
    'messages' => $messages,
    'notifications' => $notifications,
    'files' => $files,
    'quizAttempts' => $quizattempts,
    'forumDiscussions' => $forumdiscussions,
    'skippedFiles' => $skippedfiles,
    'skippedHistoryRecords' => $skippedhistoryrecords,
    'unsupportedModules' => array_keys($unsupportedmodules),
];
if (count($users) > 100000 || count($courses) > 10000 || count($groups) > 100000 ||
    count($groupings) > 100000 ||
    count($completions) > 1000000 || count($grades) > 1000000 || count($messages) > 500000 ||
    count($quizattempts) > 500000 || count($forumdiscussions) > 500000) {
    fwrite(STDERR, "Moodle export exceeds importer record-count limits; reduce export scope.\n");
    exit(1);
}
$json = json_encode($package, JSON_PRETTY_PRINT | JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
if ($json === false) {
    fwrite(STDERR, "Unable to encode Moodle export JSON.\n");
    exit(1);
}
if (strlen($json) > 75 * 1024 * 1024) {
    fwrite(STDERR, "Moodle export exceeds the 75 MB import limit; reduce export scope or file size.\n");
    exit(1);
}
if (file_put_contents($outputpath, $json, LOCK_EX) === false) {
    fwrite(STDERR, "Unable to write Moodle export JSON.\n");
    exit(1);
}
fwrite(STDOUT, "Exported " . count($users) . " users, " . count($courses) . " courses, " .
    count($files) . " files (" . $skippedfiles . " skipped), " . count($grades) . " grades, and " .
    count($messages) . " messages, " . count($quizattempts) . " quiz attempts, and " .
    count($forumdiscussions) . " forum discussions (" . $skippedhistoryrecords .
    " history records skipped because their users or source activities are unavailable). Unsupported activity modules: " .
    implode(', ', array_keys($unsupportedmodules)) . "\n");
