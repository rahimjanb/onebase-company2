using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_RemoveHr : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Данные удалённого HR-блока вне схем hr/recruitment. Каждый запрос защищён проверкой таблицы
            // и условием WHERE, поэтому миграция проходит и на базе, где этих данных никогда не было.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    hr_codes text[] := ARRAY['hr.read', 'hr.recruitment.read', 'hr.recruitment.manage',
                                             'hr.recruitment.hh_contacts', 'hr.recruitment.offers'];
                    hr_tools text[] := ARRAY['get_hr_leaders', 'get_hr_day', 'get_hr_employees', 'get_hr_employee',
                                             'get_hr_deviations', 'get_hr_timesheet', 'analytik_hr'];
                    hr_agents text[] := ARRAY['hr', 'analyst.hr'];
                    code text;
                BEGIN
                    -- Права HR и подбора у ролей; системная роль «HR» удаляется, только если на ней нет сотрудников.
                    IF to_regclass('public."RolePermission"') IS NOT NULL THEN
                        DELETE FROM public."RolePermission" WHERE "Code" = ANY (hr_codes);
                    END IF;
                    IF to_regclass('public."Roles"') IS NOT NULL AND to_regclass('public."UserRole"') IS NOT NULL THEN
                        DELETE FROM public."Roles" r
                        WHERE r."Name" = 'HR'
                          AND NOT EXISTS (SELECT 1 FROM public."UserRole" ur WHERE ur."RoleId" = r."Id");
                    END IF;

                    -- Раздел «HR», права подбора и отключённые уведомления «HR» у сотрудников.
                    IF to_regclass('public."Users"') IS NOT NULL THEN
                        UPDATE public."Users" SET "Sections" = array_remove("Sections", 'hr')
                        WHERE "Sections" IS NOT NULL AND 'hr' = ANY ("Sections");
                        UPDATE public."Users" SET "NotificationMutes" = NULLIF(array_remove("NotificationMutes", 'hr'), '{}')
                        WHERE "NotificationMutes" IS NOT NULL AND 'hr' = ANY ("NotificationMutes");
                        FOREACH code IN ARRAY hr_codes || ARRAY['recruitment'] LOOP
                            UPDATE public."Users" SET "Rights" = array_remove("Rights", code)
                            WHERE "Rights" IS NOT NULL AND code = ANY ("Rights");
                        END LOOP;
                    END IF;

                    -- Уведомления о заявках на подбор и сигналах подбора.
                    IF to_regclass('work."Notifications"') IS NOT NULL THEN
                        DELETE FROM work."Notifications"
                        WHERE "Kind" IN ('HiringRequest', 'HiringRequestStatus', 'RecruitmentAlert');
                    END IF;

                    -- Подключения Verifix и HeadHunter (вместе с сохранёнными ключами).
                    IF to_regclass('public."Integrations"') IS NOT NULL THEN
                        DELETE FROM public."Integrations" WHERE "Code" IN ('verifix', 'hh');
                    END IF;

                    -- AI-агенты «HR» и «analyst.hr», их инструменты и источники знаний.
                    IF to_regclass('public."AgentToolGrants"') IS NOT NULL THEN
                        DELETE FROM public."AgentToolGrants"
                        WHERE "AgentCode" = ANY (hr_agents) OR "ToolName" = ANY (hr_tools);
                    END IF;
                    IF to_regclass('ai."AgentKnowledgeSources"') IS NOT NULL THEN
                        DELETE FROM ai."AgentKnowledgeSources"
                        WHERE "AgentCode" = ANY (hr_agents) OR "SourceCode" = 'hr.attendance';
                    END IF;
                    IF to_regclass('ai."Agents"') IS NOT NULL THEN
                        DELETE FROM ai."Agents" WHERE "Code" = ANY (hr_agents);
                    END IF;

                    -- Диалоговые агенты-рекрутеры и агенты отдела HR (ответы и черновики удаляются каскадом).
                    IF to_regclass('ai."DialogAgents"') IS NOT NULL THEN
                        DELETE FROM ai."DialogAgents" WHERE "Kind" = 'recruiter' OR "Department" = 'hr';
                    END IF;

                    -- Неотправленные сообщения отдела HR в очереди Telegram больше некому подтверждать.
                    IF to_regclass('telegram."OutgoingMessages"') IS NOT NULL THEN
                        UPDATE telegram."OutgoingMessages"
                        SET "Status" = 'Cancelled', "Error" = 'HR-блок удалён.'
                        WHERE "Department" = 'hr' AND "Status" = 'Pending';
                    END IF;

                    -- Журнал синхронизации Verifix.
                    IF to_regclass('public."SystemLogs"') IS NOT NULL THEN
                        DELETE FROM public."SystemLogs" WHERE "Source" = 'verifix';
                    END IF;

                    -- Сигналы аналитика и AI по персоналу и подбору.
                    IF to_regclass('analytik."Insights"') IS NOT NULL THEN
                        DELETE FROM analytik."Insights"
                        WHERE "Module" = 'hr'
                           OR "Rule" LIKE 'hr.%'
                           OR "Rule" IN ('quality.verifix_sync', 'quality.hr_schedule')
                           OR "RequiredPermission" = ANY (hr_codes);
                    END IF;
                    IF to_regclass('ai."Alerts"') IS NOT NULL THEN
                        DELETE FROM ai."Alerts"
                        WHERE "Category" = 'hr' OR "RequiredPermission" = ANY (hr_codes);
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "AiInterviewItems",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "AiInterviewReports",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "ApplicationComments",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "ApplicationEvents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "AttendanceEvents",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "CandidateComparisons",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateConsents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateContacts",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateDuplicates",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateResumes",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateScores",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateSkills",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "CandidateSources",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "ConsentTexts",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "ContactSuppressions",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "DialogReads",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Exceptions",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhApiCalls",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhConnection",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhContactOpenings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhMatchScores",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhNegotiations",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspectEvents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhSearchRuns",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhSearchSettings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhVacancySearches",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "IntentEvents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Internships",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "InterviewFeedback",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "InterviewSettings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Jobs",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Leads",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Offers",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Publications",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "References",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "ReplacementDecisions",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "Settings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Sources",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "SyncRuns",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "SyncStates",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "TimesheetDays",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "VacancyHhEvents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyInterviewers",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestions",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestionSettings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhMatches",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Interviews",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestionSets",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspectResumes",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Applications",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspects",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Vacancies",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "Candidates",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HiringRequests",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "OrgNodes",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "Employees",
                schema: "hr");

            migrationBuilder.DropIndex(
                name: "IX_DialogAgentReplies_CandidateId",
                schema: "ai",
                table: "DialogAgentReplies");

            migrationBuilder.DropColumn(
                name: "CanDiscussSalary",
                schema: "ai",
                table: "DialogAgents");

            migrationBuilder.DropColumn(
                name: "CanScheduleInterviews",
                schema: "ai",
                table: "DialogAgents");

            migrationBuilder.DropColumn(
                name: "FollowUpHours",
                schema: "ai",
                table: "DialogAgents");

            migrationBuilder.DropColumn(
                name: "ScreeningQuestions",
                schema: "ai",
                table: "DialogAgents");

            migrationBuilder.DropColumn(
                name: "CandidateId",
                schema: "ai",
                table: "DialogAgentReplies");

            migrationBuilder.DropColumn(
                name: "InterviewId",
                schema: "ai",
                table: "DialogAgentReplies");

            migrationBuilder.DropColumn(
                name: "ResumeId",
                schema: "telegram",
                table: "ConversationMessages");

            // Схемы удаляются без CASCADE и только пустыми: если в них осталось что-то, чего нет в модели, миграция их не трогает.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    s text;
                BEGIN
                    FOREACH s IN ARRAY ARRAY['recruitment', 'hr'] LOOP
                        IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid = t.typnamespace WHERE n.nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_proc f JOIN pg_namespace n ON n.oid = f.pronamespace WHERE n.nspname = s) THEN
                            EXECUTE format('DROP SCHEMA %I', s);
                        END IF;
                    END LOOP;
                END $$;
                """);
        }

        /// <summary>HR-блок удалён вместе с данными; откат не поддерживается — восстановите базу из резервной копии.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Company2_RemoveHr: удалённый HR-блок не восстанавливается. Восстановите базу из резервной копии.");
        }
    }
}
