-- Queries the service runs against the "employees" database.
--
-- There is no handwritten SQL: Entity Framework Core (Npgsql provider) generates every statement below.
-- They were recorded from the running service, one call per feature. @names are bound parameters.
-- "..." marks the same column list repeated, spelled out once per table here:
--
--   employee columns (E):  e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
--   line columns     (P):  p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
--   user columns     (U):  u.id, u.email, u.identity_id, u.name
--   attendance cols  (A):  a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id,
--                          a.production_line_code, a.production_line_id, a.production_line_name, a.recorded_by_id,
--                          a.shift_end, a.shift_id, a.shift_name, a.shift_start, a.status, a.work_date
--   staffing cols    (L):  l.production_line_id, l.shift_id, l.expected_operators
--
-- Every statement runs on its own connection from a pool, in autocommit, except where a "transaction" note says
-- otherwise (EF wraps the statements of one save in a transaction).


-- 1. EMPLOYEES -------------------------------------------------------------------------------------------------

-- 1.1 List employees (paged; every filter is optional and added only when given).
--     Search by number -> employee_number = @number. Search by text -> the four ILIKE conditions.
SELECT count(*)::int
FROM employees AS e
WHERE e.department = @department
  AND (e.full_name ILIKE @pattern ESCAPE '' OR e.line ILIKE @pattern ESCAPE '' OR e.area ILIKE @pattern ESCAPE '' OR e.processes ILIKE @pattern ESCAPE '');

SELECT e.employee_number, e.full_name, e.department, e.area, e.line, e.processes, e.hire_date
FROM employees AS e
WHERE e.department = @department
  AND (e.full_name ILIKE @pattern ESCAPE '' OR e.line ILIKE @pattern ESCAPE '' OR e.area ILIKE @pattern ESCAPE '' OR e.processes ILIKE @pattern ESCAPE '')
ORDER BY e.employee_number
LIMIT @pageSize OFFSET @offset;

-- 1.2 Summary
SELECT count(*)::int FROM employees AS e;

SELECT e.department, count(*)::int
FROM employees AS e
GROUP BY e.department
ORDER BY e.department;

SELECT e.line, count(*)::int
FROM employees AS e
GROUP BY e.line
ORDER BY e.line;

SELECT max(e.updated_at_utc) FROM employees AS e;

-- 1.3 Plant structure (also used to list the areas and lines in 6.1)
SELECT e.area, e.line, count(*)::int
FROM employees AS e
GROUP BY e.area, e.line;

-- 1.4 Excel import (one transaction; nothing is deleted). Matches on employee_number.
SELECT e.id, e.area, e.department, e.employee_number, e.full_name, e.hire_date, e.line, e.processes, e.updated_at_utc
FROM employees AS e
WHERE e.employee_number = ANY (@numbers);

INSERT INTO employees (area, department, employee_number, full_name, hire_date, line, processes, updated_at_utc)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)
RETURNING id;

UPDATE employees SET full_name = @p0, updated_at_utc = @p1   -- only the columns that changed are set
WHERE id = @p2;

-- 1.5 Health check
SELECT 1;


-- 2. SIGN-IN ---------------------------------------------------------------------------------------------------

-- A person signs in (identity_id is the identity provider's subject; a scan station uses 'station:<line id>').
SELECT u.id, u.email, u.identity_id, u.name
FROM users AS u
WHERE u.identity_id = @identityId
LIMIT 1;

INSERT INTO users (email, identity_id, name)
VALUES (@p0, @p1, @p2)
RETURNING id;

UPDATE users SET email = @p0, name = @p1   -- only the columns that changed are set
WHERE id = @p2;

-- A scan station identifies itself with its key (stored hashed).
SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
FROM production_lines AS p
WHERE p.station_key_hash = @keyHash AND p.is_active
LIMIT 1;


-- 3. SHIFTS ----------------------------------------------------------------------------------------------------

SELECT s.id, s.name, s.start_time
FROM shifts AS s
ORDER BY s.start_time;

SELECT s.id, s.name, s.start_time
FROM shifts AS s
WHERE s.id = @id
LIMIT 1;

SELECT EXISTS (SELECT 1 FROM shifts AS s WHERE s.name = @name);                       -- on create
SELECT EXISTS (SELECT 1 FROM shifts AS s WHERE s.name = @name AND s.id <> @excludingId);  -- on update

INSERT INTO shifts (name, start_time)
VALUES (@p0, @p1)
RETURNING id;

UPDATE shifts SET name = @p0, start_time = @p1   -- only the columns that changed are set
WHERE id = @p2;

DELETE FROM shifts
WHERE id = @p0;


-- 4. PRODUCTION LINES AND STAFFING -----------------------------------------------------------------------------

-- 4.1 List lines with their staffing
SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       l.production_line_id, l.shift_id, l.expected_operators
FROM production_lines AS p
LEFT JOIN line_staffing AS l ON p.id = l.production_line_id
ORDER BY p.code, p.id, l.production_line_id;

SELECT a.production_line_id AS "LineId", count(*)::int AS "Count"
FROM attendance_records AS a
GROUP BY a.production_line_id;

-- 4.2 One line with its staffing (also used before every update, delete and station-key change)
SELECT p0.id, p0.area, p0.code, p0.employee_area, p0.employee_line, p0.is_active, p0.name, p0.station_key_hash,
       l.production_line_id, l.shift_id, l.expected_operators
FROM (
    SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
    FROM production_lines AS p
    WHERE p.id = @id
    LIMIT 1
) AS p0
LEFT JOIN line_staffing AS l ON p0.id = l.production_line_id
ORDER BY p0.id, l.production_line_id;

-- 4.3 Create / update / delete a line
SELECT EXISTS (SELECT 1 FROM production_lines AS p WHERE p.code = @code);                          -- on create
SELECT EXISTS (SELECT 1 FROM production_lines AS p WHERE p.code = @code AND p.id <> @excludingId);  -- on update
SELECT s.id FROM shifts AS s;
SELECT EXISTS (SELECT 1 FROM attendance_records AS a WHERE a.production_line_id = @id);             -- before delete

INSERT INTO production_lines (area, code, employee_area, employee_line, is_active, name, station_key_hash)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)
RETURNING id;

INSERT INTO line_staffing (production_line_id, shift_id, expected_operators)
VALUES (@p7, @p8, @p9);

UPDATE production_lines SET name = @p0   -- only the columns that changed are set (also station_key_hash, is_active, ...)
WHERE id = @p1;

UPDATE line_staffing SET expected_operators = @p0
WHERE production_line_id = @p1 AND shift_id = @p2;

DELETE FROM line_staffing
WHERE production_line_id = @p0 AND shift_id = @p1;

DELETE FROM production_lines
WHERE id = @p0;

-- 4.4 Active line (with its staffing) used when someone checks in
SELECT p0.id, p0.area, p0.code, p0.employee_area, p0.employee_line, p0.is_active, p0.name, p0.station_key_hash,
       l.production_line_id, l.shift_id, l.expected_operators
FROM (
    SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
    FROM production_lines AS p
    WHERE p.id = @productionLineId AND p.is_active
    LIMIT 1
) AS p0
LEFT JOIN line_staffing AS l ON p0.id = l.production_line_id
ORDER BY p0.id, l.production_line_id;


-- 5. TRACKED AREAS AND UNTRACKED LINES -------------------------------------------------------------------------

SELECT t.id, t.name FROM tracked_areas AS t ORDER BY t.name;
SELECT t.id, t.name FROM tracked_areas AS t;
SELECT t.name FROM tracked_areas AS t;

SELECT u.id, u.area, u.line FROM untracked_lines AS u ORDER BY u.area, u.line;
SELECT u.id, u.area, u.line FROM untracked_lines AS u;

INSERT INTO tracked_areas (name)
VALUES (@p0)
RETURNING id;

DELETE FROM tracked_areas
WHERE id = @p0;

INSERT INTO untracked_lines (area, line)
VALUES (@p0, @p1)
RETURNING id;

DELETE FROM untracked_lines
WHERE id = @p0;


-- 6. EMPLOYEE LOOKUPS (read-only) ------------------------------------------------------------------------------

SELECT e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
FROM employees AS e
ORDER BY e.employee_number;

SELECT e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
FROM employees AS e
WHERE e.id = @id          -- or: e.employee_number = @number
LIMIT 1;


-- 7. ATTENDANCE ------------------------------------------------------------------------------------------------

-- 7.1 One record with employee, line and recording user (also used before check-out, correction and delete)
SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
       a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
       a.shift_start, a.status, a.work_date,
       e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes,
       p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       u.id, u.email, u.identity_id, u.name
FROM attendance_records AS a
INNER JOIN employees AS e ON a.employee_id = e.id
INNER JOIN production_lines AS p ON a.production_line_id = p.id
INNER JOIN users AS u ON a.recorded_by_id = u.id
WHERE a.id = @id
LIMIT 1;

-- 7.2 List (paged). Every filter is optional and added only when given:
--       a.work_date >= @from | a.work_date <= @to | a.production_line_id = @lineId | a.employee_id = @employeeId
--       a.shift_id = @shiftId | a.status = @status | a.check_out_at IS NULL (open only)
--       (e.employee_number::text ILIKE @pattern ESCAPE '' OR e.full_name ILIKE @pattern ESCAPE '')   -- search
SELECT count(*)::int
FROM attendance_records AS a
INNER JOIN employees AS e ON a.employee_id = e.id
WHERE a.work_date >= @from AND a.work_date <= @to AND a.production_line_id = @lineId
  AND a.employee_id = @employeeId AND a.shift_id = @shiftId AND a.check_out_at IS NULL
  AND (e.employee_number::text ILIKE @pattern ESCAPE '' OR e.full_name ILIKE @pattern ESCAPE '');

SELECT s.id, s.check_in_at, s.check_out_at, s.check_out_kind, s.created_at, s.employee_id, s.production_line_code,
       s.production_line_id, s.production_line_name, s.recorded_by_id, s.shift_end, s.shift_id, s.shift_name,
       s.shift_start, s.status, s.work_date,
       s.id0, s.area, s.department, s.hire_date, s.line, s.full_name, s.employee_number, s.processes,
       p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       u.id, u.email, u.identity_id, u.name
FROM (
    SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
           a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
           a.shift_start, a.status, a.work_date,
           e.id AS id0, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
    FROM attendance_records AS a
    INNER JOIN employees AS e ON a.employee_id = e.id
    WHERE a.work_date >= @from AND a.work_date <= @to AND a.production_line_id = @lineId
      AND a.employee_id = @employeeId AND a.shift_id = @shiftId AND a.check_out_at IS NULL
      AND (e.employee_number::text ILIKE @pattern ESCAPE '' OR e.full_name ILIKE @pattern ESCAPE '')
    ORDER BY a.work_date DESC, a.check_in_at DESC, a.id DESC
    LIMIT @pageSize OFFSET @offset
) AS s
INNER JOIN production_lines AS p ON s.production_line_id = p.id
INNER JOIN users AS u ON s.recorded_by_id = u.id
ORDER BY s.work_date DESC, s.check_in_at DESC, s.id DESC;

-- 7.3 A station's list (same as 7.2 without the employee join, filtered by line and shift)
SELECT count(*)::int
FROM attendance_records AS a
WHERE a.work_date >= @from AND a.work_date <= @to AND a.production_line_id = @lineId AND a.shift_id = @shiftId;

SELECT a0.id, a0.check_in_at, a0.check_out_at, a0.check_out_kind, a0.created_at, a0.employee_id, a0.production_line_code,
       a0.production_line_id, a0.production_line_name, a0.recorded_by_id, a0.shift_end, a0.shift_id, a0.shift_name,
       a0.shift_start, a0.status, a0.work_date,
       e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes,
       p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       u.id, u.email, u.identity_id, u.name
FROM (
    SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
           a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
           a.shift_start, a.status, a.work_date
    FROM attendance_records AS a
    WHERE a.work_date >= @from AND a.work_date <= @to AND a.production_line_id = @lineId AND a.shift_id = @shiftId
    ORDER BY a.work_date DESC, a.check_in_at DESC, a.id DESC
    LIMIT @pageSize OFFSET @offset
) AS a0
INNER JOIN employees AS e ON a0.employee_id = e.id
INNER JOIN production_lines AS p ON a0.production_line_id = p.id
INNER JOIN users AS u ON a0.recorded_by_id = u.id
ORDER BY a0.work_date DESC, a0.check_in_at DESC, a0.id DESC;

-- 7.4 Check-in (manual, or by scanning a badge: the employee is first found with
--     SELECT ... FROM employees AS e WHERE e.employee_number = @number LIMIT 1)
SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
       a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
       a.shift_start, a.status, a.work_date
FROM attendance_records AS a
WHERE a.employee_id = @employeeId AND a.check_out_at IS NULL     -- the employee's open stint
LIMIT 1;

SELECT EXISTS (
    SELECT 1
    FROM attendance_records AS a
    WHERE a.employee_id = @employeeId AND a.work_date = @workDate AND a.shift_id = @shiftId AND a.check_out_kind = 'EndOfDay');

SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
       a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
       a.shift_start, a.status, a.work_date
FROM attendance_records AS a
WHERE a.employee_id = @employeeId AND a.work_date = @workDate AND a.shift_id = @shiftId   -- first check-in of the day
ORDER BY a.check_in_at
LIMIT 1;

INSERT INTO attendance_records (check_in_at, check_out_at, check_out_kind, created_at, employee_id, production_line_code,
                                production_line_id, production_line_name, recorded_by_id, shift_end, shift_id, shift_name,
                                shift_start, status, work_date)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14)
RETURNING id;

-- 7.5 Check-out and correction
UPDATE attendance_records SET check_out_at = @p0, check_out_kind = @p1
WHERE id = @p2;

UPDATE attendance_records SET check_in_at = @p0, check_out_at = @p1, status = @p2   -- only the columns that changed are set
WHERE id = @p3;

-- 7.6 Delete a record
DELETE FROM attendance_records
WHERE id = @p0;


-- 8. LIVE DASHBOARD --------------------------------------------------------------------------------------------

SELECT l.production_line_id, l.shift_id, l.expected_operators
FROM line_staffing AS l
WHERE l.shift_id = @shiftId;

SELECT a.production_line_id AS "LineId", count(*)::int AS "CheckedIn",
       count(*) FILTER (WHERE a.status = 'Late')::int AS "Late",
       count(*) FILTER (WHERE a.check_out_at IS NULL)::int AS "OnSite"
FROM attendance_records AS a
WHERE a.work_date = @date AND a.shift_id = @shiftId AND (a.check_out_kind <> 'Transfer' OR a.check_out_kind IS NULL)
GROUP BY a.production_line_id;

SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
FROM production_lines AS p
WHERE p.is_active OR p.id = ANY (@recordLineIds)
ORDER BY p.area, p.code;

SELECT a0.id, a0.check_in_at, a0.check_out_at, a0.check_out_kind, a0.created_at, a0.employee_id, a0.production_line_code,
       a0.production_line_id, a0.production_line_name, a0.recorded_by_id, a0.shift_end, a0.shift_id, a0.shift_name,
       a0.shift_start, a0.status, a0.work_date,
       e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes,
       p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       u.id, u.email, u.identity_id, u.name
FROM (
    SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
           a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
           a.shift_start, a.status, a.work_date
    FROM attendance_records AS a
    WHERE a.work_date = @date
    ORDER BY a.created_at DESC, a.id DESC
    LIMIT @listSize
) AS a0
INNER JOIN employees AS e ON a0.employee_id = e.id
INNER JOIN production_lines AS p ON a0.production_line_id = p.id
INNER JOIN users AS u ON a0.recorded_by_id = u.id
ORDER BY a0.created_at DESC, a0.id DESC;


-- 9. DAILY REPORT ----------------------------------------------------------------------------------------------

SELECT e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
FROM employees AS e;

SELECT p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash
FROM production_lines AS p;

SELECT a.id, a.check_in_at, a.check_out_at, a.check_out_kind, a.created_at, a.employee_id, a.production_line_code,
       a.production_line_id, a.production_line_name, a.recorded_by_id, a.shift_end, a.shift_id, a.shift_name,
       a.shift_start, a.status, a.work_date,
       p.id, p.area, p.code, p.employee_area, p.employee_line, p.is_active, p.name, p.station_key_hash,
       e.id, e.area, e.department, e.hire_date, e.line, e.full_name, e.employee_number, e.processes
FROM attendance_records AS a
INNER JOIN production_lines AS p ON a.production_line_id = p.id
INNER JOIN employees AS e ON a.employee_id = e.id
WHERE a.work_date = @workDate;   -- plus AND a.shift_id = @shiftId when a shift is chosen
