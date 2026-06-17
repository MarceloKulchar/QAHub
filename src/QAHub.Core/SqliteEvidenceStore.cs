using Microsoft.Data.Sqlite;
using System.Globalization;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;

namespace QAHub.Core;

/// <summary>
/// Almacén local SQLite. Una conexión por operación (patrón recomendado para
/// Microsoft.Data.Sqlite; el pooling interno hace que sea barato).
/// Si se provee <c>recordHmacKey</c>, cada registro de evidencia se firma y
/// encadena con <see cref="EvidenceRecordChain"/> al insertarse.
/// </summary>
public sealed class SqliteEvidenceStore : IEvidenceStore
{
    private readonly string _connectionString;
    private readonly byte[]? _recordHmacKey;

    public SqliteEvidenceStore(string databasePath, byte[]? recordHmacKey = null)
    {
        _recordHmacKey = recordHmacKey;

        string? directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        }.ToString();

        Initialize();
    }

    private void Initialize()
    {
        using var conn = Open();
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode = WAL;";
            pragma.ExecuteNonQuery();
        }

        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS sessions (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT NOT NULL CHECK (length(trim(name)) > 0),
                story_ref   TEXT NOT NULL DEFAULT '',
                created_at  TEXT NOT NULL,
                closed_at   TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS evidence (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id   INTEGER NOT NULL,
                file_path    TEXT NOT NULL,
                sha256       TEXT NOT NULL CHECK (length(sha256) = 64),
                captured_at  TEXT NOT NULL,
                user_name    TEXT NOT NULL,
                machine_name TEXT NOT NULL,
                note         TEXT NOT NULL DEFAULT '',
                capture_kind TEXT NOT NULL DEFAULT 'full' CHECK (capture_kind IN ('full', 'region')),
                is_excluded  INTEGER NOT NULL DEFAULT 0,
                source_evidence_id INTEGER NULL,
                revision_kind TEXT NOT NULL DEFAULT 'capture',
                FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE RESTRICT
            );

            CREATE INDEX IF NOT EXISTS ix_evidence_session ON evidence(session_id);

            CREATE TABLE IF NOT EXISTS cpms (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id  INTEGER NOT NULL,
                name        TEXT NOT NULL CHECK (length(trim(name)) > 0),
                created_at  TEXT NOT NULL,
                FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE RESTRICT
            );

            CREATE INDEX IF NOT EXISTS ix_cpms_session ON cpms(session_id);

            CREATE TABLE IF NOT EXISTS session_fields (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id  INTEGER NOT NULL,
                name        TEXT NOT NULL CHECK (length(trim(name)) > 0),
                value       TEXT NOT NULL DEFAULT '',
                sort_order  INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE RESTRICT
            );

            CREATE INDEX IF NOT EXISTS ix_session_fields_session ON session_fields(session_id);

            CREATE TABLE IF NOT EXISTS steps (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                cpm_id      INTEGER NOT NULL,
                name        TEXT NOT NULL CHECK (length(trim(name)) > 0),
                sort_order  INTEGER NOT NULL DEFAULT 0,
                created_at  TEXT NOT NULL,
                FOREIGN KEY (cpm_id) REFERENCES cpms(id) ON DELETE RESTRICT
            );

            CREATE INDEX IF NOT EXISTS ix_steps_cpm ON steps(cpm_id);
            """;
        cmd.ExecuteNonQuery();

        EnsureColumn(conn, tx, "evidence", "is_excluded", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(conn, tx, "evidence", "source_evidence_id", "INTEGER NULL");
        EnsureColumn(conn, tx, "evidence", "revision_kind", "TEXT NOT NULL DEFAULT 'capture'");
        EnsureColumn(conn, tx, "evidence", "region_x", "INTEGER NULL");
        EnsureColumn(conn, tx, "evidence", "region_y", "INTEGER NULL");
        EnsureColumn(conn, tx, "evidence", "region_w", "INTEGER NULL");
        EnsureColumn(conn, tx, "evidence", "region_h", "INTEGER NULL");
        EnsureColumn(conn, tx, "evidence", "prev_record_hmac", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(conn, tx, "evidence", "record_hmac", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(conn, tx, "evidence", "cpm_id", "INTEGER NULL");
        EnsureColumn(conn, tx, "sessions", "active_cpm_id", "INTEGER NULL");
        if (EnsureColumn(conn, tx, "evidence", "sort_order", "INTEGER NOT NULL DEFAULT 0"))
        {
            // Migración: el orden de presentación inicial es el de inserción.
            using var seed = conn.CreateCommand();
            seed.Transaction = tx;
            seed.CommandText = "UPDATE evidence SET sort_order = id;";
            seed.ExecuteNonQuery();
        }
        EnsureColumn(conn, tx, "evidence", "is_deleted", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(conn, tx, "evidence", "step_id", "INTEGER NULL");
        EnsureColumn(conn, tx, "sessions", "active_step_id", "INTEGER NULL");
        EnsureColumn(conn, tx, "cpms", "story_ref", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(conn, tx, "cpms", "result", "TEXT NOT NULL DEFAULT 'pending'");
        EnsureColumn(conn, tx, "evidence", "tech_note", "TEXT NOT NULL DEFAULT ''");
        // v8: ejecución por paso (resultado + esperado + real).
        EnsureColumn(conn, tx, "steps", "result", "TEXT NOT NULL DEFAULT 'pending'");
        EnsureColumn(conn, tx, "steps", "expected", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(conn, tx, "steps", "actual", "TEXT NOT NULL DEFAULT ''");
        SetUserVersion(conn, tx, 8);
        tx.Commit();
    }

    /// <returns>true si la columna no existía y fue agregada.</returns>
    private static bool EnsureColumn(SqliteConnection conn, SqliteTransaction tx, string table, string column, string definition)
    {
        using (var info = conn.CreateCommand())
        {
            info.Transaction = tx;
            info.CommandText = $"PRAGMA table_info({table});";
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }

        using var alter = conn.CreateCommand();
        alter.Transaction = tx;
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
        return true;
    }

    private static void SetUserVersion(SqliteConnection conn, SqliteTransaction tx, int version)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA user_version = {version};";
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            """;
        cmd.ExecuteNonQuery();
        return conn;
    }

    public TestSession CreateSession(string name, string storyRef)
    {
        var now = DateTimeOffset.Now;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO sessions (name, story_ref, created_at) VALUES ($n, $s, $c); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$s", storyRef);
        cmd.Parameters.AddWithValue("$c", now.ToString("O"));
        var id = (long)cmd.ExecuteScalar()!;

        return new TestSession { Id = id, Name = name, StoryRef = storyRef, CreatedAt = now };
    }

    public TestSession? GetActiveSession()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, story_ref, created_at, closed_at, active_cpm_id, active_step_id FROM sessions WHERE closed_at IS NULL ORDER BY id DESC LIMIT 1;";
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadSession(r) : null;
    }

    public Cpm CreateCpm(long sessionId, string name)
    {
        var now = DateTimeOffset.Now;
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO cpms (session_id, name, created_at) VALUES ($sid, $n, $c); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$c", now.ToString("O"));
        var id = (long)cmd.ExecuteScalar()!;

        // Un CPM recién creado pasa a ser el destino de las próximas capturas.
        using var activate = conn.CreateCommand();
        activate.Transaction = tx;
        activate.CommandText = "UPDATE sessions SET active_cpm_id = $cpm WHERE id = $sid;";
        activate.Parameters.AddWithValue("$cpm", id);
        activate.Parameters.AddWithValue("$sid", sessionId);
        activate.ExecuteNonQuery();

        tx.Commit();
        return new Cpm { Id = id, SessionId = sessionId, Name = name, CreatedAt = now, Result = "pending" };
    }

    public void RenameCpm(long cpmId, string name)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE cpms SET name = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$id", cpmId);
        cmd.ExecuteNonQuery();
    }

    public void SetCpmResult(long cpmId, string result)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE cpms SET result = $r WHERE id = $id;";
        cmd.Parameters.AddWithValue("$r", result);
        cmd.Parameters.AddWithValue("$id", cpmId);
        cmd.ExecuteNonQuery();
    }

    public void SetCpmStoryRef(long cpmId, string storyRef)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE cpms SET story_ref = $s WHERE id = $id;";
        cmd.Parameters.AddWithValue("$s", storyRef);
        cmd.Parameters.AddWithValue("$id", cpmId);
        cmd.ExecuteNonQuery();
    }

    public void RenameStep(long stepId, string name)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE steps SET name = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$id", stepId);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<Cpm> GetCpms(long sessionId)
    {
        var list = new List<Cpm>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, session_id, name, created_at, story_ref, result FROM cpms WHERE session_id = $sid ORDER BY id ASC;";
        cmd.Parameters.AddWithValue("$sid", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Cpm
            {
                Id = r.GetInt64(0),
                SessionId = r.GetInt64(1),
                Name = r.GetString(2),
                CreatedAt = ParseDate(r.GetString(3)),
                StoryRef = r.GetString(4),
                Result = r.GetString(5)
            });
        }
        return list;
    }

    public void SetActiveCpm(long sessionId, long? cpmId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        // Cambiar de CPM limpia el paso activo: los pasos pertenecen a un CPM.
        cmd.CommandText = "UPDATE sessions SET active_cpm_id = $cpm, active_step_id = NULL WHERE id = $sid;";
        cmd.Parameters.AddWithValue("$cpm", cpmId is null ? DBNull.Value : cpmId);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.ExecuteNonQuery();
    }

    public Step CreateStep(long cpmId, string name)
    {
        var now = DateTimeOffset.Now;
        using var conn = Open();
        using var order = conn.CreateCommand();
        order.CommandText = "SELECT COALESCE(MAX(sort_order), 0) + 1 FROM steps WHERE cpm_id = $cpm;";
        order.Parameters.AddWithValue("$cpm", cpmId);
        long sortOrder = (long)order.ExecuteScalar()!;

        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO steps (cpm_id, name, sort_order, created_at) VALUES ($cpm, $n, $o, $c); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$cpm", cpmId);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$o", sortOrder);
        cmd.Parameters.AddWithValue("$c", now.ToString("O"));
        var id = (long)cmd.ExecuteScalar()!;
        return new Step { Id = id, CpmId = cpmId, Name = name, SortOrder = sortOrder, CreatedAt = now };
    }

    public IReadOnlyList<Step> GetSteps(long cpmId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, cpm_id, name, sort_order, created_at, result, expected, actual FROM steps WHERE cpm_id = $cpm ORDER BY sort_order ASC, id ASC;";
        cmd.Parameters.AddWithValue("$cpm", cpmId);
        return ReadSteps(cmd);
    }

    public IReadOnlyList<Step> GetStepsForSession(long sessionId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT s.id, s.cpm_id, s.name, s.sort_order, s.created_at, s.result, s.expected, s.actual
            FROM steps s JOIN cpms c ON c.id = s.cpm_id
            WHERE c.session_id = $sid
            ORDER BY s.cpm_id ASC, s.sort_order ASC, s.id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        return ReadSteps(cmd);
    }

    private static IReadOnlyList<Step> ReadSteps(SqliteCommand cmd)
    {
        var list = new List<Step>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Step
            {
                Id = r.GetInt64(0),
                CpmId = r.GetInt64(1),
                Name = r.GetString(2),
                SortOrder = r.GetInt64(3),
                CreatedAt = ParseDate(r.GetString(4)),
                Result = r.GetString(5),
                Expected = r.GetString(6),
                Actual = r.GetString(7)
            });
        }
        return list;
    }

    public void SetStepResult(long stepId, string result) => UpdateStepColumn(stepId, "result", result);
    public void SetStepExpected(long stepId, string expected) => UpdateStepColumn(stepId, "expected", expected);
    public void SetStepActual(long stepId, string actual) => UpdateStepColumn(stepId, "actual", actual);

    private void UpdateStepColumn(long stepId, string column, string value)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"UPDATE steps SET {column} = $v WHERE id = $id;";
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$id", stepId);
        cmd.ExecuteNonQuery();
    }

    public void SetActiveStep(long sessionId, long? stepId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET active_step_id = $step WHERE id = $sid;";
        cmd.Parameters.AddWithValue("$step", stepId is null ? DBNull.Value : stepId);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.ExecuteNonQuery();
    }

    public void AssignEvidenceStep(long evidenceId, long? stepId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET step_id = $step WHERE id = $id;";
        cmd.Parameters.AddWithValue("$step", stepId is null ? DBNull.Value : stepId);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void UpdateSession(long sessionId, string name, string storyRef)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET name = $n, story_ref = $s WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$s", storyRef);
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
    }

    public void CloseSession(long sessionId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET closed_at = $c WHERE id = $id AND closed_at IS NULL;";
        cmd.Parameters.AddWithValue("$c", DateTimeOffset.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<TestSession> GetSessions()
    {
        var list = new List<TestSession>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, story_ref, created_at, closed_at, active_cpm_id, active_step_id FROM sessions ORDER BY id DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadSession(r));
        return list;
    }

    public Evidence AddEvidence(Evidence e)
    {
        using var conn = Open();
        // Transacción: el INSERT y la firma encadenada deben ser atómicos para
        // que ningún lector vea un registro firmable sin firma.
        using var tx = conn.BeginTransaction();

        string prevHmac = string.Empty;
        if (_recordHmacKey is not null)
        {
            using var prev = conn.CreateCommand();
            prev.Transaction = tx;
            prev.CommandText =
                "SELECT record_hmac FROM evidence WHERE session_id = $sid ORDER BY id DESC LIMIT 1;";
            prev.Parameters.AddWithValue("$sid", e.SessionId);
            prevHmac = prev.ExecuteScalar() as string ?? string.Empty;
        }

        using (var nextOrder = conn.CreateCommand())
        {
            nextOrder.Transaction = tx;
            nextOrder.CommandText =
                "SELECT COALESCE(MAX(sort_order), 0) + 1 FROM evidence WHERE session_id = $sid;";
            nextOrder.Parameters.AddWithValue("$sid", e.SessionId);
            e.SortOrder = (long)nextOrder.ExecuteScalar()!;
        }

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO evidence (
                session_id, file_path, sha256, captured_at, user_name, machine_name, note,
                capture_kind, is_excluded, source_evidence_id, revision_kind,
                region_x, region_y, region_w, region_h, prev_record_hmac, record_hmac, cpm_id,
                sort_order, is_deleted, step_id, tech_note)
            VALUES ($sid, $fp, $sha, $cap, $usr, $mac, $note, $kind, $excluded, $source, $revision,
                $rx, $ry, $rw, $rh, $prev, '', $cpm, $order, 0, $step, $tech);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$sid", e.SessionId);
        cmd.Parameters.AddWithValue("$fp", e.FilePath);
        cmd.Parameters.AddWithValue("$sha", e.Sha256);
        cmd.Parameters.AddWithValue("$cap", e.CapturedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$usr", e.UserName);
        cmd.Parameters.AddWithValue("$mac", e.MachineName);
        cmd.Parameters.AddWithValue("$note", e.Note);
        cmd.Parameters.AddWithValue("$kind", e.CaptureKind);
        cmd.Parameters.AddWithValue("$excluded", e.IsExcluded ? 1 : 0);
        cmd.Parameters.AddWithValue("$source", e.SourceEvidenceId is null ? DBNull.Value : e.SourceEvidenceId);
        cmd.Parameters.AddWithValue("$revision", e.RevisionKind);
        cmd.Parameters.AddWithValue("$rx", e.RegionX is null ? DBNull.Value : e.RegionX);
        cmd.Parameters.AddWithValue("$ry", e.RegionY is null ? DBNull.Value : e.RegionY);
        cmd.Parameters.AddWithValue("$rw", e.RegionWidth is null ? DBNull.Value : e.RegionWidth);
        cmd.Parameters.AddWithValue("$rh", e.RegionHeight is null ? DBNull.Value : e.RegionHeight);
        cmd.Parameters.AddWithValue("$prev", prevHmac);
        cmd.Parameters.AddWithValue("$cpm", e.CpmId is null ? DBNull.Value : e.CpmId);
        cmd.Parameters.AddWithValue("$order", e.SortOrder);
        cmd.Parameters.AddWithValue("$step", e.StepId is null ? DBNull.Value : e.StepId);
        cmd.Parameters.AddWithValue("$tech", e.TechNote);
        e.Id = (long)cmd.ExecuteScalar()!;

        if (_recordHmacKey is not null)
        {
            // El HMAC incluye el id, que recién existe tras el INSERT.
            e.PrevRecordHmac = prevHmac;
            e.RecordHmac = EvidenceRecordChain.ComputeHmac(e, prevHmac, _recordHmacKey);

            using var sign = conn.CreateCommand();
            sign.Transaction = tx;
            sign.CommandText = "UPDATE evidence SET record_hmac = $hmac WHERE id = $id;";
            sign.Parameters.AddWithValue("$hmac", e.RecordHmac);
            sign.Parameters.AddWithValue("$id", e.Id);
            sign.ExecuteNonQuery();
        }

        tx.Commit();
        return e;
    }

    public IReadOnlyList<Evidence> GetEvidence(long sessionId, bool includeDeleted = false)
    {
        var list = new List<Evidence>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT id, session_id, file_path, sha256, captured_at, user_name, machine_name, note,
                   capture_kind, is_excluded, source_evidence_id, revision_kind,
                   region_x, region_y, region_w, region_h, prev_record_hmac, record_hmac, cpm_id,
                   sort_order, is_deleted, step_id, tech_note
            FROM evidence WHERE session_id = $sid {(includeDeleted ? "" : "AND is_deleted = 0")}
            ORDER BY sort_order ASC, id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Evidence
            {
                Id = r.GetInt64(0),
                SessionId = r.GetInt64(1),
                FilePath = r.GetString(2),
                Sha256 = r.GetString(3),
                CapturedAt = ParseDate(r.GetString(4)),
                UserName = r.GetString(5),
                MachineName = r.GetString(6),
                Note = r.GetString(7),
                CaptureKind = r.GetString(8),
                IsExcluded = r.GetInt64(9) != 0,
                SourceEvidenceId = r.IsDBNull(10) ? null : r.GetInt64(10),
                RevisionKind = r.GetString(11),
                RegionX = r.IsDBNull(12) ? null : (int)r.GetInt64(12),
                RegionY = r.IsDBNull(13) ? null : (int)r.GetInt64(13),
                RegionWidth = r.IsDBNull(14) ? null : (int)r.GetInt64(14),
                RegionHeight = r.IsDBNull(15) ? null : (int)r.GetInt64(15),
                PrevRecordHmac = r.GetString(16),
                RecordHmac = r.GetString(17),
                CpmId = r.IsDBNull(18) ? null : r.GetInt64(18),
                SortOrder = r.GetInt64(19),
                IsDeleted = r.GetInt64(20) != 0,
                StepId = r.IsDBNull(21) ? null : r.GetInt64(21),
                TechNote = r.GetString(22)
            });
        }
        return list;
    }

    public IReadOnlyList<RecordIntegrityResult> VerifyRecordChain(long sessionId)
    {
        // La cadena se firma en orden de INSERCIÓN (id), no de presentación, e
        // incluye las eliminadas lógicamente: reordenar o eliminar desde la app
        // nunca rompe la cadena; un DELETE físico externo sí.
        var evidence = GetEvidence(sessionId, includeDeleted: true)
            .OrderBy(e => e.Id)
            .ToList();
        if (_recordHmacKey is null)
        {
            // Sin clave no se puede afirmar nada sobre los registros.
            return evidence
                .Select(e => new RecordIntegrityResult(e.Id, RecordIntegrityStatus.Unsigned,
                    "Sin clave de integridad disponible para verificar"))
                .ToList();
        }

        return EvidenceRecordChain.VerifyChain(evidence, _recordHmacKey);
    }

    public void UpdateTechNote(long evidenceId, string techNote)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET tech_note = $t WHERE id = $id;";
        cmd.Parameters.AddWithValue("$t", techNote);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void UpdateNote(long evidenceId, string note)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET note = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", note);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void SetExcluded(long evidenceId, bool isExcluded)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET is_excluded = $excluded WHERE id = $id;";
        cmd.Parameters.AddWithValue("$excluded", isExcluded ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void AssignEvidenceCpm(long evidenceId, long? cpmId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET cpm_id = $cpm WHERE id = $id;";
        cmd.Parameters.AddWithValue("$cpm", cpmId is null ? DBNull.Value : cpmId);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void SetDeleted(long evidenceId, bool isDeleted)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE evidence SET is_deleted = $deleted WHERE id = $id;";
        cmd.Parameters.AddWithValue("$deleted", isDeleted ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", evidenceId);
        cmd.ExecuteNonQuery();
    }

    public void ReorderEvidence(long sessionId, IReadOnlyList<long> orderedIds)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE evidence SET sort_order = $order WHERE id = $id AND session_id = $sid;";
        var orderParam = cmd.Parameters.Add("$order", SqliteType.Integer);
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        cmd.Parameters.AddWithValue("$sid", sessionId);

        for (int i = 0; i < orderedIds.Count; i++)
        {
            orderParam.Value = i + 1;
            idParam.Value = orderedIds[i];
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<SessionField> GetSessionFields(long sessionId)
    {
        var list = new List<SessionField>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT name, value FROM session_fields WHERE session_id = $sid ORDER BY sort_order ASC, id ASC;";
        cmd.Parameters.AddWithValue("$sid", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new SessionField(r.GetString(0), r.GetString(1)));
        return list;
    }

    public void SetSessionFields(long sessionId, IReadOnlyList<SessionField> fields)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM session_fields WHERE session_id = $sid;";
            clear.Parameters.AddWithValue("$sid", sessionId);
            clear.ExecuteNonQuery();
        }

        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText =
            "INSERT INTO session_fields (session_id, name, value, sort_order) VALUES ($sid, $n, $v, $o);";
        insert.Parameters.AddWithValue("$sid", sessionId);
        var nameParam = insert.Parameters.Add("$n", SqliteType.Text);
        var valueParam = insert.Parameters.Add("$v", SqliteType.Text);
        var orderParam = insert.Parameters.Add("$o", SqliteType.Integer);

        for (int i = 0; i < fields.Count; i++)
        {
            nameParam.Value = fields[i].Name;
            valueParam.Value = fields[i].Value;
            orderParam.Value = i + 1;
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static TestSession ReadSession(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Name = r.GetString(1),
        StoryRef = r.GetString(2),
        CreatedAt = ParseDate(r.GetString(3)),
        ClosedAt = r.IsDBNull(4) ? null : ParseDate(r.GetString(4)),
        ActiveCpmId = r.IsDBNull(5) ? null : r.GetInt64(5),
        ActiveStepId = r.IsDBNull(6) ? null : r.GetInt64(6)
    };

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
