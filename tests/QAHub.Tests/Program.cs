using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using QAHub.Core;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;
using QAHub.Engine;
using QAHub.Shell;

var tests = new (string Name, Action Run)[]
{
    ("Sqlite store round-trips sessions and evidence", SqliteStoreRoundTripsSessionsAndEvidence),
    ("Sqlite store tracks exclusion and derived evidence", SqliteStoreTracksExclusionAndDerivedEvidence),
    ("Sqlite store rejects orphan evidence", SqliteStoreRejectsOrphanEvidence),
    ("Integrity verifier detects OK/missing/mismatch", IntegrityVerifierDetectsStatuses),
    ("Pipeline cleans up final file when store registration fails", PipelineCleansUpFileWhenStoreRegistrationFails),
    ("Docx exporter writes a manifest next to the report", DocxExporterWritesManifest),
    ("Record chain signs evidence and verifies OK", RecordChainSignsAndVerifies),
    ("Record chain detects a tampered record", RecordChainDetectsTampering),
    ("Record chain detects a deleted record", RecordChainDetectsDeletion),
    ("Record chain reports legacy unsigned records", RecordChainReportsLegacyUnsigned),
    ("Pipeline persists region coordinates for exact recapture", PipelinePersistsRegionCoordinates),
    ("Dpapi integrity key round-trips and is protected at rest", DpapiKeyRoundTrips),
    ("Store tracks CPMs and active CPM assignment", CpmRoundTripAndActiveAssignment),
    ("Docx exporter groups evidence by CPM", DocxExporterGroupsByCpm),
    ("Pdf exporter writes a well-formed PDF with manifest", PdfExporterWritesWellFormedPdf),
    ("Reordering evidence persists and keeps the chain intact", ReorderPersistsAndKeepsChain),
    ("Soft delete hides evidence but preserves chain and trace", SoftDeleteHidesButPreservesChain),
    ("Session fields round-trip and reach docx + manifest", SessionFieldsReachReport),
    ("Steps round-trip, capture assigns active step, docx sections by step", StepsRoundTripAndReport),
    ("Step execution result/expected/actual round-trips and reaches docx + manifest", StepExecutionRoundTripAndReport),
    ("CPM result/HU and tech note round-trip and reach docx + manifest", CpmResultStoryRefTechNoteReport),
    ("Bulk case parser splits cases and steps", BulkCaseParserSplitsCasesAndSteps),
    ("ALM Excel importer parses cases and steps", AlmExcelImporterParsesCasesAndSteps),
    ("ALM fetch_test parser maps a test to an importable case", AlmFetchParserMapsTestToCase)
};

int failed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {test.Name}");
        Console.Error.WriteLine(ex);
    }
}

return failed == 0 ? 0 : 1;

static void SqliteStoreRoundTripsSessionsAndEvidence()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"));
    var session = store.CreateSession("Smoke", "HU-1");
    var file = Path.Combine(scope.Root, "evidence.png");
    File.WriteAllText(file, "hello");

    var evidence = store.AddEvidence(new Evidence
    {
        SessionId = session.Id,
        FilePath = file,
        Sha256 = new string('A', 64),
        CapturedAt = DateTimeOffset.Parse("2026-01-01T10:00:00-03:00"),
        UserName = "DOMAIN\\tester",
        MachineName = "QA-01",
        CaptureKind = "full"
    });

    var loaded = store.GetEvidence(session.Id).Single();
    Assert(evidence.Id > 0, "Evidence id should be assigned.");
    Assert(loaded.FilePath == file, "Evidence file path should round-trip.");
    Assert(loaded.Sha256 == new string('A', 64), "Evidence hash should round-trip.");
    Assert(!loaded.IsExcluded, "Evidence should be included by default.");
    Assert(loaded.RevisionKind == "capture", "Evidence should default to capture revision.");
}

static void SqliteStoreTracksExclusionAndDerivedEvidence()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"));
    var session = store.CreateSession("Smoke", "HU-1");

    var original = store.AddEvidence(new Evidence
    {
        SessionId = session.Id,
        FilePath = Path.Combine(scope.Root, "original.png"),
        Sha256 = new string('C', 64),
        CapturedAt = DateTimeOffset.Now,
        UserName = "tester",
        MachineName = "QA-01",
        CaptureKind = "full"
    });

    store.SetExcluded(original.Id, true);

    var annotation = store.AddEvidence(new Evidence
    {
        SessionId = session.Id,
        FilePath = Path.Combine(scope.Root, "annotation.png"),
        Sha256 = new string('D', 64),
        CapturedAt = DateTimeOffset.Now,
        UserName = "tester",
        MachineName = "QA-01",
        CaptureKind = "full",
        SourceEvidenceId = original.Id,
        RevisionKind = "annotation"
    });

    var loaded = store.GetEvidence(session.Id);
    Assert(loaded.Single(e => e.Id == original.Id).IsExcluded, "Excluded flag should persist.");
    Assert(loaded.Single(e => e.Id == annotation.Id).SourceEvidenceId == original.Id, "Source evidence should persist.");
    Assert(loaded.Single(e => e.Id == annotation.Id).RevisionKind == "annotation", "Revision kind should persist.");
}

static void SqliteStoreRejectsOrphanEvidence()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"));

    AssertThrows(() => store.AddEvidence(new Evidence
    {
        SessionId = 999,
        FilePath = "missing.png",
        Sha256 = new string('B', 64),
        CapturedAt = DateTimeOffset.Now,
        UserName = "tester",
        MachineName = "QA-01",
        CaptureKind = "full"
    }), "Orphan evidence should fail when SQLite foreign keys are enabled.");
}

static void IntegrityVerifierDetectsStatuses()
{
    using var scope = new TempAppHome();
    var file = Path.Combine(scope.Root, "evidence.bin");
    File.WriteAllText(file, "official");
    string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
    var evidence = new Evidence { FilePath = file, Sha256 = hash };

    Assert(EvidenceIntegrityVerifier.Verify(evidence).Status == EvidenceIntegrityStatus.Ok, "Hash should match.");

    File.WriteAllText(file, "tampered");
    Assert(EvidenceIntegrityVerifier.Verify(evidence).Status == EvidenceIntegrityStatus.HashMismatch, "Tampering should be detected.");

    File.Delete(file);
    Assert(EvidenceIntegrityVerifier.Verify(evidence).Status == EvidenceIntegrityStatus.MissingFile, "Missing file should be detected.");
}

static void PipelineCleansUpFileWhenStoreRegistrationFails()
{
    using var scope = new TempAppHome();
    var store = new FailingStore();
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());

    AssertThrows(() => pipeline.Process("png bytes"u8.ToArray(), "full"), "Store failure should surface.");
    string sessionFolder = AppPaths.SessionFolder(FailingStore.SessionId);
    bool hasFinalPng = Directory.Exists(sessionFolder)
        && Directory.EnumerateFiles(sessionFolder, "*.png").Any();

    Assert(!hasFinalPng, "Pipeline should clean up final PNG when DB registration fails.");
}

static void DocxExporterWritesManifest()
{
    using var scope = new TempAppHome();
    var exporter = new DocxExporter();
    var session = new TestSession
    {
        Id = 1,
        Name = "Smoke",
        StoryRef = "HU-1",
        CreatedAt = DateTimeOffset.Parse("2026-01-01T10:00:00-03:00")
    };

    var evidence = new[]
    {
        new Evidence
        {
            Id = 7,
            SessionId = 1,
            FilePath = Path.Combine(scope.Root, "missing.png"),
            Sha256 = new string('A', 64),
            CapturedAt = DateTimeOffset.Parse("2026-01-01T10:05:00-03:00"),
            UserName = "tester",
            MachineName = "QA-01",
            CaptureKind = "region",
            RegionX = 10,
            RegionY = 20,
            RegionWidth = 300,
            RegionHeight = 200,
            RecordHmac = new string('B', 64)
        }
    };

    var output = exporter.Export(session, Array.Empty<SessionField>(), Array.Empty<Cpm>(), Array.Empty<Step>(), evidence, scope.Root);
    string manifest = Path.Combine(
        Path.GetDirectoryName(output)!,
        Path.GetFileNameWithoutExtension(output) + ".manifest.json");

    Assert(File.Exists(output), "Docx should be written.");
    Assert(File.Exists(manifest), "Manifest should be written next to docx.");
    string manifestText = File.ReadAllText(manifest);
    Assert(manifestText.Contains("\"session\"", StringComparison.Ordinal), "Manifest should include session metadata.");
    Assert(manifestText.Contains("\"record_hmac\"", StringComparison.Ordinal), "Manifest should include the record chain HMACs.");
    Assert(manifestText.Contains("\"region\"", StringComparison.Ordinal), "Manifest should include region coordinates.");
    Assert(manifestText.Contains("\"cpms\"", StringComparison.Ordinal), "Manifest should include the CPM structure.");
}

static void CpmRoundTripAndActiveAssignment()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());
    var session = pipeline.EnsureActiveSession();

    var cpm1 = store.CreateCpm(session.Id, "CPM-001 Login");
    Assert(store.GetActiveSession()!.ActiveCpmId == cpm1.Id, "Creating a CPM should make it active.");

    var first = pipeline.Process("png"u8.ToArray(), "full");
    Assert(first.CpmId == cpm1.Id, "Capture should land in the active CPM.");

    var cpm2 = store.CreateCpm(session.Id, "CPM-002 Pagos");
    var second = pipeline.Process("png"u8.ToArray(), "full");
    Assert(second.CpmId == cpm2.Id, "Capture should follow the newly active CPM.");

    store.AssignEvidenceCpm(first.Id, cpm2.Id);
    var loaded = store.GetEvidence(session.Id);
    Assert(loaded.Single(ev => ev.Id == first.Id).CpmId == cpm2.Id, "Evidence should be reassignable to another CPM.");
    Assert(store.VerifyRecordChain(session.Id).All(r => r.IsValid), "Reassigning CPM must not break the record chain.");

    store.SetActiveCpm(session.Id, null);
    Assert(store.GetActiveSession()!.ActiveCpmId is null, "Active CPM should be clearable.");
    Assert(store.GetCpms(session.Id).Count == 2, "Both CPMs should round-trip.");
}

static void DocxExporterGroupsByCpm()
{
    using var scope = new TempAppHome();
    var exporter = new DocxExporter();
    var session = new TestSession { Id = 1, Name = "Smoke", CreatedAt = DateTimeOffset.Now };
    var cpms = new[]
    {
        new Cpm { Id = 1, SessionId = 1, Name = "CPM-001 Login", CreatedAt = DateTimeOffset.Now },
        new Cpm { Id = 2, SessionId = 1, Name = "CPM-002 Pagos", CreatedAt = DateTimeOffset.Now }
    };
    var grouped = NewEvidence(1, scope.Root, "a.png", 'A');
    grouped.Id = 1;
    grouped.CpmId = 1;
    var general = NewEvidence(1, scope.Root, "b.png", 'B');
    general.Id = 2;

    string output = exporter.Export(session, Array.Empty<SessionField>(), cpms, Array.Empty<Step>(), new[] { grouped, general }, scope.Root);

    using var zip = System.IO.Compression.ZipFile.OpenRead(output);
    using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
    string xml = reader.ReadToEnd();
    Assert(xml.Contains("CPM: CPM-001 Login"), "Docx should contain a section for the first CPM.");
    Assert(xml.Contains("CPM: CPM-002 Pagos"), "Docx should contain a section for the empty CPM too.");
    Assert(xml.Contains("(Sin evidencias incluidas en este CPM)"), "Empty CPM should be visible as such.");
    Assert(xml.Contains("Evidencias generales"), "Evidence without CPM should land in the general section.");
}

static void PdfExporterWritesWellFormedPdf()
{
    using var scope = new TempAppHome();
    string imagePath = Path.Combine(scope.Root, "shot.png");
    using (var bmp = new System.Drawing.Bitmap(16, 16))
    {
        using (var g = System.Drawing.Graphics.FromImage(bmp))
            g.Clear(System.Drawing.Color.CornflowerBlue);
        bmp.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
    }

    var exporter = new PdfExporter();
    var session = new TestSession { Id = 1, Name = "Smoke", StoryRef = "HU-1", CreatedAt = DateTimeOffset.Now };
    var cpms = new[] { new Cpm { Id = 1, SessionId = 1, Name = "CPM-001 Login", CreatedAt = DateTimeOffset.Now } };
    var withImage = NewEvidence(1, scope.Root, "shot.png", 'A');
    withImage.Id = 1;
    withImage.CpmId = 1;
    var missing = NewEvidence(1, scope.Root, "missing.png", 'B');
    missing.Id = 2;

    string output = exporter.Export(session, Array.Empty<SessionField>(), cpms, Array.Empty<Step>(), new[] { withImage, missing }, scope.Root);

    byte[] pdf = File.ReadAllBytes(output);
    string text = System.Text.Encoding.Latin1.GetString(pdf);
    Assert(text.StartsWith("%PDF-1.4", StringComparison.Ordinal), "PDF header expected.");
    Assert(text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal), "PDF EOF marker expected.");
    Assert(text.Contains("/Type /Catalog"), "PDF catalog expected.");
    Assert(text.Contains("/Count 3"), "Cover page plus two evidence pages expected.");
    Assert(text.Contains("/Subtype /Image"), "Embedded image expected.");

    string manifest = Path.Combine(
        Path.GetDirectoryName(output)!,
        Path.GetFileNameWithoutExtension(output) + ".manifest.json");
    Assert(File.Exists(manifest), "Manifest should be written next to the PDF.");
}

static void ReorderPersistsAndKeepsChain()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Order", "HU-1");

    var a = store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));
    var b = store.AddEvidence(NewEvidence(session.Id, scope.Root, "b.png", 'B'));
    var c = store.AddEvidence(NewEvidence(session.Id, scope.Root, "c.png", 'C'));

    Assert(store.GetEvidence(session.Id).Select(e => e.Id).SequenceEqual(new[] { a.Id, b.Id, c.Id }),
        "Default order should be insertion order.");

    // Mover c al principio.
    store.ReorderEvidence(session.Id, new[] { c.Id, a.Id, b.Id });
    Assert(store.GetEvidence(session.Id).Select(e => e.Id).SequenceEqual(new[] { c.Id, a.Id, b.Id }),
        "Presentation order should follow the persisted sort_order.");

    // Reordenar (que cambia sort_order) NO debe romper la cadena, que se firma por id.
    Assert(store.VerifyRecordChain(session.Id).All(r => r.IsValid),
        "Reordering must not break the record chain.");
}

static void SoftDeleteHidesButPreservesChain()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Delete", "HU-1");

    store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));
    var b = store.AddEvidence(NewEvidence(session.Id, scope.Root, "b.png", 'B'));
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "c.png", 'C'));

    store.SetDeleted(b.Id, true);

    Assert(store.GetEvidence(session.Id).Count == 2, "Deleted evidence should be hidden by default.");
    Assert(store.GetEvidence(session.Id).All(e => e.Id != b.Id), "Hidden list should not contain the deleted one.");
    Assert(store.GetEvidence(session.Id, includeDeleted: true).Count == 3, "Deleted evidence should be visible on demand.");
    Assert(store.GetEvidence(session.Id, includeDeleted: true).Single(e => e.Id == b.Id).IsDeleted,
        "Deleted flag should persist.");

    // El registro y la cadena siguen intactos (no hay DELETE físico).
    Assert(store.VerifyRecordChain(session.Id).All(r => r.IsValid),
        "Soft delete must not break the record chain.");

    // Restaurable.
    store.SetDeleted(b.Id, false);
    Assert(store.GetEvidence(session.Id).Count == 3, "Restore should bring the evidence back.");

    // El reporte excluye eliminadas y el manifest las traza.
    store.SetDeleted(b.Id, true);
    var exporter = new DocxExporter();
    var sessionRow = store.GetSessions().Single(s => s.Id == session.Id);
    string output = exporter.Export(sessionRow, Array.Empty<SessionField>(), store.GetCpms(session.Id),
        store.GetStepsForSession(session.Id), store.GetEvidence(session.Id, includeDeleted: true), scope.Root);
    string manifest = File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".manifest.json"));
    Assert(manifest.Contains("\"deleted_evidence\": 1"), "Manifest should count the deleted evidence.");
    Assert(manifest.Contains("\"is_deleted\": true"), "Manifest should trace the deleted flag.");
}

static void CpmResultStoryRefTechNoteReport()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());
    var session = pipeline.EnsureActiveSession();

    var cpm = store.CreateCpm(session.Id, "CPM-010 Transferencia");
    store.SetCpmResult(cpm.Id, "fail");
    store.SetCpmStoryRef(cpm.Id, "HU-4521");

    var ev = pipeline.Process("png"u8.ToArray(), "full");
    store.UpdateTechNote(ev.Id, "//input[@id='monto']");

    var loadedCpm = store.GetCpms(session.Id).Single();
    Assert(loadedCpm.Result == "fail", "CPM result should round-trip.");
    Assert(loadedCpm.StoryRef == "HU-4521", "CPM story ref should round-trip.");
    Assert(store.GetEvidence(session.Id).Single().TechNote == "//input[@id='monto']", "Tech note should round-trip.");
    Assert(store.VerifyRecordChain(session.Id).All(r => r.IsValid), "Tech note (mutable) must not break the chain.");

    var exporter = new DocxExporter();
    var sessionRow = store.GetSessions().Single(s => s.Id == session.Id);
    string output = exporter.Export(sessionRow, Array.Empty<SessionField>(), store.GetCpms(session.Id),
        store.GetStepsForSession(session.Id), store.GetEvidence(session.Id), scope.Root);

    using var zip = System.IO.Compression.ZipFile.OpenRead(output);
    using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
    string xml = reader.ReadToEnd();
    Assert(xml.Contains("Resultado: Fail"), "Docx should print the CPM result.");
    Assert(xml.Contains("HU-4521"), "Docx should print the CPM story ref.");
    Assert(xml.Contains("//input[@id='monto']"), "Docx should print the tech note.");

    string manifest = File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".manifest.json"));
    Assert(manifest.Contains("\"result_summary\""), "Manifest should include the result summary.");
    Assert(manifest.Contains("\"tech_note\""), "Manifest should include the tech note.");
}

static void StepsRoundTripAndReport()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());
    var session = pipeline.EnsureActiveSession();

    var cpm = store.CreateCpm(session.Id, "CPM-001 Login");        // queda activo
    var step1 = store.CreateStep(cpm.Id, "Paso 1 ingresar usuario");
    store.SetActiveStep(session.Id, step1.Id);

    var first = pipeline.Process("png"u8.ToArray(), "full");
    Assert(first.CpmId == cpm.Id && first.StepId == step1.Id, "Capture should land in the active CPM and step.");

    var step2 = store.CreateStep(cpm.Id, "Paso 2 validar token");
    Assert(store.GetSteps(cpm.Id).Count == 2, "Both steps should round-trip.");
    store.SetActiveStep(session.Id, step2.Id);
    var second = pipeline.Process("png"u8.ToArray(), "full");
    Assert(second.StepId == step2.Id, "Capture should follow the newly active step.");

    // Reasignar de paso no rompe la cadena.
    store.AssignEvidenceStep(first.Id, step2.Id);
    Assert(store.GetEvidence(session.Id).Single(e => e.Id == first.Id).StepId == step2.Id, "Step reassignable.");
    Assert(store.VerifyRecordChain(session.Id).All(r => r.IsValid), "Step changes must not break the record chain.");

    // Cambiar el CPM activo limpia el paso activo.
    store.SetActiveCpm(session.Id, null);
    Assert(store.GetActiveSession()!.ActiveStepId is null, "Switching CPM clears the active step.");

    // El docx secciona por paso.
    var exporter = new DocxExporter();
    var sessionRow = store.GetSessions().Single(s => s.Id == session.Id);
    string output = exporter.Export(sessionRow, Array.Empty<SessionField>(), store.GetCpms(session.Id),
        store.GetStepsForSession(session.Id), store.GetEvidence(session.Id), scope.Root);
    using var zip = System.IO.Compression.ZipFile.OpenRead(output);
    using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
    string xml = reader.ReadToEnd();
    Assert(xml.Contains("Paso: Paso 2 validar token"), "Docx should contain a step sub-section.");

    string manifest = File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".manifest.json"));
    Assert(manifest.Contains("\"steps\""), "Manifest should include the steps structure.");
}

static void StepExecutionRoundTripAndReport()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());
    var session = pipeline.EnsureActiveSession();

    var cpm = store.CreateCpm(session.Id, "CPM-EXEC");
    var step = store.CreateStep(cpm.Id, "Paso ejecutado");
    store.SetActiveStep(session.Id, step.Id);
    pipeline.Process("png"u8.ToArray(), "full");

    store.SetStepResult(step.Id, "fail");
    store.SetStepExpected(step.Id, "Se ve el dashboard");
    store.SetStepActual(step.Id, "Error 500 en pantalla");

    var roundTrip = store.GetSteps(cpm.Id).Single();
    Assert(roundTrip.Result == "fail", "Step result should round-trip.");
    Assert(roundTrip.Expected == "Se ve el dashboard", "Step expected should round-trip.");
    Assert(roundTrip.Actual == "Error 500 en pantalla", "Step actual should round-trip.");

    var exporter = new DocxExporter();
    var sessionRow = store.GetSessions().Single(s => s.Id == session.Id);
    string output = exporter.Export(sessionRow, Array.Empty<SessionField>(), store.GetCpms(session.Id),
        store.GetStepsForSession(session.Id), store.GetEvidence(session.Id), scope.Root);
    using var zip = System.IO.Compression.ZipFile.OpenRead(output);
    using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
    string xml = reader.ReadToEnd();
    Assert(xml.Contains("Resultado del paso: Fail"), "Docx should show the step execution result.");
    Assert(xml.Contains("Error 500 en pantalla"), "Docx should show the step actual result.");

    string manifest = File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".manifest.json"));
    Assert(manifest.Contains("\"actual\""), "Manifest should include the step actual field.");
}

static void SessionFieldsReachReport()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Fields", "HU-1");
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));

    store.SetSessionFields(session.Id, new[]
    {
        new SessionField("QA", "María Pérez"),
        new SessionField("Legajo", "12345")
    });

    var loaded = store.GetSessionFields(session.Id);
    Assert(loaded.Count == 2 && loaded[0].Name == "QA" && loaded[1].Value == "12345",
        "Session fields should round-trip in order.");

    var exporter = new DocxExporter();
    var sessionRow = store.GetSessions().Single(s => s.Id == session.Id);
    string output = exporter.Export(sessionRow, loaded, store.GetCpms(session.Id),
        store.GetStepsForSession(session.Id), store.GetEvidence(session.Id), scope.Root);

    using var zip = System.IO.Compression.ZipFile.OpenRead(output);
    using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
    string xml = reader.ReadToEnd();
    Assert(xml.Contains("QA: María Pérez"), "Docx cover should print the QA field.");
    Assert(xml.Contains("Legajo: 12345"), "Docx cover should print the Legajo field.");

    string manifest = File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".manifest.json"));
    Assert(manifest.Contains("\"session_fields\""), "Manifest should include session fields.");
    Assert(manifest.Contains("\"Legajo\""), "Manifest should include the field name.");
}

static void RecordChainSignsAndVerifies()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Chain", "HU-1");

    store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "b.png", 'B'));
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "c.png", 'C'));

    var loaded = store.GetEvidence(session.Id);
    Assert(loaded.All(e => e.RecordHmac.Length == 64), "Every record should carry an HMAC.");
    Assert(loaded[0].PrevRecordHmac.Length == 0, "First record should link to an empty previous HMAC.");
    Assert(loaded[1].PrevRecordHmac == loaded[0].RecordHmac, "Second record should chain to the first.");
    Assert(loaded[2].PrevRecordHmac == loaded[1].RecordHmac, "Third record should chain to the second.");

    var results = store.VerifyRecordChain(session.Id);
    Assert(results.Count == 3 && results.All(r => r.IsValid), "Untouched chain should verify OK.");
}

static void RecordChainDetectsTampering()
{
    using var scope = new TempAppHome();
    string dbPath = Path.Combine(scope.Root, "qahub.db");
    var store = new SqliteEvidenceStore(dbPath, RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Chain", "HU-1");

    var first = store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "b.png", 'B'));

    ExecuteSql(dbPath, $"UPDATE evidence SET user_name = 'intruso' WHERE id = {first.Id};");

    var results = store.VerifyRecordChain(session.Id);
    Assert(results[0].Status == RecordIntegrityStatus.RecordTampered, "Edited record should fail its HMAC.");
    Assert(results[1].Status == RecordIntegrityStatus.Ok, "Records after the edit keep a valid local HMAC.");
}

static void RecordChainDetectsDeletion()
{
    using var scope = new TempAppHome();
    string dbPath = Path.Combine(scope.Root, "qahub.db");
    var store = new SqliteEvidenceStore(dbPath, RandomNumberGenerator.GetBytes(32));
    var session = store.CreateSession("Chain", "HU-1");

    store.AddEvidence(NewEvidence(session.Id, scope.Root, "a.png", 'A'));
    var second = store.AddEvidence(NewEvidence(session.Id, scope.Root, "b.png", 'B'));
    store.AddEvidence(NewEvidence(session.Id, scope.Root, "c.png", 'C'));

    ExecuteSql(dbPath, $"DELETE FROM evidence WHERE id = {second.Id};");

    var results = store.VerifyRecordChain(session.Id);
    Assert(results.Count == 2, "Two records should remain.");
    Assert(results[0].Status == RecordIntegrityStatus.Ok, "First record should stay valid.");
    Assert(results[1].Status == RecordIntegrityStatus.ChainBroken, "Record after the deletion should report a broken chain.");
}

static void RecordChainReportsLegacyUnsigned()
{
    using var scope = new TempAppHome();
    string dbPath = Path.Combine(scope.Root, "qahub.db");

    var legacyStore = new SqliteEvidenceStore(dbPath);
    var session = legacyStore.CreateSession("Legacy", "HU-1");
    legacyStore.AddEvidence(NewEvidence(session.Id, scope.Root, "old.png", 'A'));

    var signedStore = new SqliteEvidenceStore(dbPath, RandomNumberGenerator.GetBytes(32));
    signedStore.AddEvidence(NewEvidence(session.Id, scope.Root, "new.png", 'B'));

    var results = signedStore.VerifyRecordChain(session.Id);
    Assert(results[0].Status == RecordIntegrityStatus.Unsigned, "Pre-chain record should report as unsigned.");
    Assert(results[1].Status == RecordIntegrityStatus.Ok, "Record signed after migration should verify OK.");
}

static void PipelinePersistsRegionCoordinates()
{
    using var scope = new TempAppHome();
    var store = new SqliteEvidenceStore(Path.Combine(scope.Root, "qahub.db"), RandomNumberGenerator.GetBytes(32));
    var pipeline = new EvidencePipeline(store, new PassThroughWatermark());

    var evidence = pipeline.Process("png bytes"u8.ToArray(), "region", region: (10, 20, 300, 200));

    var loaded = store.GetEvidence(evidence.SessionId).Single();
    Assert(loaded.RegionX == 10 && loaded.RegionY == 20, "Region origin should round-trip.");
    Assert(loaded.RegionWidth == 300 && loaded.RegionHeight == 200, "Region size should round-trip.");
    Assert(store.VerifyRecordChain(evidence.SessionId).Single().IsValid, "Record signed with region should verify OK.");
}

static void DpapiKeyRoundTrips()
{
    using var scope = new TempAppHome();
    byte[] first = DpapiIntegrityKey.GetOrCreate();
    byte[] second = DpapiIntegrityKey.GetOrCreate();

    Assert(first.Length == 32, "Key should be 256 bits.");
    Assert(first.SequenceEqual(second), "Key should be stable across loads.");

    byte[] atRest = File.ReadAllBytes(Path.Combine(scope.Root, "integrity.key"));
    Assert(!atRest.SequenceEqual(first), "Key at rest must be DPAPI-protected, never plaintext.");
}

static Evidence NewEvidence(long sessionId, string root, string fileName, char hashChar) => new()
{
    SessionId = sessionId,
    FilePath = Path.Combine(root, fileName),
    Sha256 = new string(hashChar, 64),
    CapturedAt = DateTimeOffset.Now,
    UserName = "tester",
    MachineName = "QA-01",
    CaptureKind = "full"
};

static void ExecuteSql(string dbPath, string sql)
{
    using var conn = new SqliteConnection($"Data Source={dbPath}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
}

static void BulkCaseParserSplitsCasesAndSteps()
{
    var cases = BulkCaseParser.Parse(
        "Login OK\n\tPaso 1: ingresar\n\tVer dashboard\nLogin bloqueado\n- Usuario inexistente");

    Assert(cases.Count == 2, "Expected 2 cases parsed.");
    Assert(cases[0].Name == "Login OK", "First case name mismatch.");
    Assert(cases[0].Steps.SequenceEqual(new[] { "ingresar", "Ver dashboard" }),
        "First case steps mismatch (step prefix should be stripped).");
    Assert(cases[1].Name == "Login bloqueado", "Second case name mismatch.");
    Assert(cases[1].Steps.SequenceEqual(new[] { "Usuario inexistente" }),
        "Second case steps mismatch (bullet should be stripped).");

    Assert(BulkCaseParser.Parse("").Count == 0, "Empty input should yield no cases.");
    // Un paso "huérfano" (sin caso previo) se trata como un caso.
    Assert(BulkCaseParser.Parse("\torphan").Count == 1, "Leading indented line should become a case.");
}

static void AlmExcelImporterParsesCasesAndSteps()
{
    string path = Path.Combine(Path.GetTempPath(), $"qahub_alm_{Guid.NewGuid():N}.xlsx");
    try
    {
        BuildSampleAlmXlsx(path);
        var cases = AlmCaseImporter.Parse(path);

        Assert(cases.Count == 2, "Expected 2 cases imported.");
        Assert(cases[0].Name == "CPM01 - Login", "First case name mismatch.");
        Assert(cases[0].Steps.Select(s => s.Name).SequenceEqual(new[] { "Ingresar credenciales", "Ver dashboard" }),
            "First case steps mismatch (Description column).");
        Assert(cases[1].Name == "CPM02 - Logout", "Second case name mismatch.");
        Assert(cases[1].Steps.Select(s => s.Name).SequenceEqual(new[] { "Cerrar sesión" }), "Second case steps mismatch.");
        // El resultado esperado de cada paso viene de la columna "Expected Result".
        Assert(cases[0].Steps[0].Expected == "Login OK", "First step expected result mismatch.");

        // La referencia se arma con la metadata de ALM (Test ID / Prioridad / Tipo / Estado).
        Assert(cases[0].Reference.Contains("ALM 648005"), "Reference should include the ALM Test ID.");
        Assert(cases[0].Reference.Contains("Prioridad: Baja"), "Reference should include Prioridad.");
        Assert(cases[0].Reference.Contains("Tipo: Manual"), "Reference should include Tipo.");
        Assert(cases[0].Reference.Contains("Estado: Activo"), "Reference should include Estado.");
        Assert(cases[1].Reference.Contains("ALM 649000"), "Second case reference should include its Test ID.");
    }
    finally
    {
        try { File.Delete(path); } catch { /* best effort */ }
    }

    // Construye un .xlsx con SHARED STRINGS (igual que un export real de ALM).
    static void BuildSampleAlmXlsx(string path)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var wbPart = doc.AddWorkbookPart();
        wbPart.Workbook = new Workbook();

        var sstPart = wbPart.AddNewPart<SharedStringTablePart>();
        sstPart.SharedStringTable = new SharedStringTable();
        var interned = new Dictionary<string, int>();
        int Intern(string s)
        {
            if (interned.TryGetValue(s, out int i)) return i;
            sstPart.SharedStringTable.Append(new SharedStringItem(new Text(s)));
            i = interned.Count;
            interned[s] = i;
            return i;
        }

        var wsPart = wbPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        wsPart.Worksheet = new Worksheet(sheetData);
        var sheets = wbPart.Workbook.AppendChild(new Sheets());
        sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(wsPart), SheetId = 1, Name = "Sheet1" });

        Cell SC(string colRef, string text) => new()
        {
            CellReference = colRef,
            DataType = CellValues.SharedString,
            CellValue = new CellValue(Intern(text).ToString())
        };
        Row R(uint r, params Cell[] cs)
        {
            var row = new Row { RowIndex = r };
            foreach (var c in cs) row.Append(c);
            return row;
        }

        sheetData.Append(R(1, SC("A1", "Test ID"), SC("B1", "Nombre Test"), SC("C1", "Step Name (Design Steps)"),
            SC("D1", "Description (Design Steps)"), SC("E1", "Prioridad"), SC("F1", "Tipo"), SC("G1", "Estado"),
            SC("H1", "Expected Result (Design Steps)")));
        sheetData.Append(R(2, SC("A2", "648005"), SC("B2", "CPM01 - Login"), SC("C2", "Step 1"),
            SC("D2", "Ingresar credenciales"), SC("E2", "Baja"), SC("F2", "Manual"), SC("G2", "Activo"), SC("H2", "Login OK")));
        sheetData.Append(R(3, SC("C3", "Step 2"), SC("D3", "Ver dashboard"), SC("H3", "Dashboard visible")));
        sheetData.Append(R(4, SC("A4", "649000"), SC("B4", "CPM02 - Logout"), SC("C4", "Step 1"),
            SC("D4", "Cerrar sesión"), SC("E4", "Alta"), SC("F4", "Manual"), SC("G4", "Activo"), SC("H4", "Sesión cerrada")));
        wbPart.Workbook.Save();
    }
}

static void AlmFetchParserMapsTestToCase()
{
    // Salida real de fetch_test (test 651356, abreviada; un paso con descripción/esperado).
    const string json = """
    {
      "success": true,
      "test_id": "651356",
      "step_count": 2,
      "steps": [
        { "step-order": "1", "name": "Precondicion", "description": "", "expected": "", "id": "8249680", "parent-id": "651356" },
        { "step-order": "2", "name": "Step 1", "description": "Ingresar credenciales", "expected": "Login OK", "id": "8249681", "parent-id": "651356" }
      ],
      "message": "ok",
      "version": "1.0.0"
    }
    """;

    var test = AlmTestParser.Parse(json);
    Assert(test.TestId == "651356", "fetch_test id should parse.");
    Assert(test.Steps.Count == 2, "Two steps should parse.");
    Assert(test.Steps[0].Name == "Precondicion" && test.Steps[0].Order == 1, "First step name/order mismatch.");
    Assert(test.Steps[1].Description == "Ingresar credenciales", "Step description mismatch.");

    var imported = AlmTestParser.ToImportedCase(test);
    Assert(imported.Name == "ALM 651356", "Case name should be ALM <test id>.");
    Assert(imported.Reference == "ALM 651356", "Reference should be the ALM test id (traceability).");
    Assert(imported.Steps[0].Name == "Precondicion", "Empty description should fall back to the step name.");
    Assert(imported.Steps[1].Name == "Ingresar credenciales", "Non-empty description should be the step name.");
    Assert(imported.Steps[1].Expected == "Login OK", "Expected result should carry through.");

    AssertThrows(() => AlmTestParser.Parse("{\"success\": false, \"message\": \"no existe\"}"),
        "Parser should throw on a failed fetch_test response.");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertThrows(Action action, string message)
{
    try
    {
        action();
    }
    catch
    {
        return;
    }

    throw new InvalidOperationException(message);
}

sealed class TempAppHome : IDisposable
{
    private readonly string? _previousHome;

    public TempAppHome()
    {
        _previousHome = Environment.GetEnvironmentVariable("QAHUB_HOME");
        Root = Path.Combine(Path.GetTempPath(), "QAHub.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable("QAHUB_HOME", Root);
    }

    public string Root { get; }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("QAHUB_HOME", _previousHome);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch
        {
            // Test cleanup is best-effort; failures should not hide assertion output.
        }
    }
}

sealed class FailingStore : IEvidenceStore
{
    public const long SessionId = 42;

    public TestSession CreateSession(string name, string storyRef) => throw new NotSupportedException();
    public TestSession? GetActiveSession() => new() { Id = SessionId, Name = "Failing", CreatedAt = DateTimeOffset.Now };
    public void UpdateSession(long sessionId, string name, string storyRef) => throw new NotSupportedException();
    public void CloseSession(long sessionId) => throw new NotSupportedException();
    public IReadOnlyList<TestSession> GetSessions() => throw new NotSupportedException();
    public Cpm CreateCpm(long sessionId, string name) => throw new NotSupportedException();
    public void RenameCpm(long cpmId, string name) => throw new NotSupportedException();
    public void SetCpmResult(long cpmId, string result) => throw new NotSupportedException();
    public void SetCpmStoryRef(long cpmId, string storyRef) => throw new NotSupportedException();
    public void RenameStep(long stepId, string name) => throw new NotSupportedException();
    public void SetStepResult(long stepId, string result) => throw new NotSupportedException();
    public void SetStepExpected(long stepId, string expected) => throw new NotSupportedException();
    public void SetStepActual(long stepId, string actual) => throw new NotSupportedException();
    public IReadOnlyList<Cpm> GetCpms(long sessionId) => throw new NotSupportedException();
    public void SetActiveCpm(long sessionId, long? cpmId) => throw new NotSupportedException();
    public void AssignEvidenceCpm(long evidenceId, long? cpmId) => throw new NotSupportedException();
    public Step CreateStep(long cpmId, string name) => throw new NotSupportedException();
    public IReadOnlyList<Step> GetSteps(long cpmId) => throw new NotSupportedException();
    public IReadOnlyList<Step> GetStepsForSession(long sessionId) => throw new NotSupportedException();
    public void SetActiveStep(long sessionId, long? stepId) => throw new NotSupportedException();
    public void AssignEvidenceStep(long evidenceId, long? stepId) => throw new NotSupportedException();
    public Evidence AddEvidence(Evidence evidence) => throw new InvalidOperationException("DB unavailable");
    public IReadOnlyList<Evidence> GetEvidence(long sessionId, bool includeDeleted = false) => throw new NotSupportedException();
    public void UpdateNote(long evidenceId, string note) => throw new NotSupportedException();
    public void UpdateTechNote(long evidenceId, string techNote) => throw new NotSupportedException();
    public void SetExcluded(long evidenceId, bool isExcluded) => throw new NotSupportedException();
    public void SetDeleted(long evidenceId, bool isDeleted) => throw new NotSupportedException();
    public void ReorderEvidence(long sessionId, IReadOnlyList<long> orderedIds) => throw new NotSupportedException();
    public IReadOnlyList<SessionField> GetSessionFields(long sessionId) => throw new NotSupportedException();
    public void SetSessionFields(long sessionId, IReadOnlyList<SessionField> fields) => throw new NotSupportedException();
    public IReadOnlyList<RecordIntegrityResult> VerifyRecordChain(long sessionId) => throw new NotSupportedException();
}

sealed class PassThroughWatermark : IWatermarkService
{
    public byte[] ApplyAuditWatermark(byte[] png, DateTimeOffset timestamp, string user, string machine) => png;
}
