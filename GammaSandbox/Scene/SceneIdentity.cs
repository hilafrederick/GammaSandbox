using System;
using System.Collections.Immutable;
using System.Linq;

namespace GammaSandbox.Scene;

public enum SceneScopeKind
{
    MainWorkspace,
    ExperimentSetupDraft
}

/// <summary>
/// Identifies an independent scene consumer scope (main workspace vs isolated Experiment Setup draft).
/// Never included in content digests so identical physical setups share immutable geometry across scopes.
/// </summary>
public readonly record struct SceneScopeId(SceneScopeKind Kind, string ScopeKey)
{
    public static SceneScopeId ForMain(string key = "main") =>
        new(SceneScopeKind.MainWorkspace, string.IsNullOrWhiteSpace(key) ? "main" : key.Trim());

    public static SceneScopeId ForDraft(string? key = null) =>
        new(SceneScopeKind.ExperimentSetupDraft, string.IsNullOrWhiteSpace(key) ? Guid.NewGuid().ToString("N") : key.Trim());

    public bool IsDraft => Kind == SceneScopeKind.ExperimentSetupDraft;
    public override string ToString() => $"{Kind}:{ScopeKey}";
}

/// <summary>
/// Monotonic revision token scoped to a single consumer so stale or superseded async responses are discarded.
/// </summary>
public readonly record struct SceneRevisionId(SceneScopeId Scope, long Generation)
{
    public bool Supersedes(SceneRevisionId other) => Scope == other.Scope && Generation > other.Generation;
    public SceneRevisionId Next() => new(Scope, Generation + 1);
    public override string ToString() => $"{Scope}@{Generation}";
}

/// <summary>
/// Deterministic content digest of normalized physical geometry inputs (detector, source geometry/placement,
/// environment/atmosphere/shield/room/enabled custom objects, custom materials).
/// Excludes scope, camera, palette, selection, acquisition progress, seeds and run settings.
/// </summary>
public readonly record struct GeometryRequestDigest(int CanonicalSchemaVersion, string Value)
{
    public const string HashAlgorithm = "SHA-256";

    public static readonly GeometryRequestDigest Invalid = new(SceneContractVersions.CanonicalGeometrySchemaVersion, string.Empty);

    public bool IsValid => CanonicalSchemaVersion > 0 && !string.IsNullOrEmpty(Value);

    public override string ToString() => IsValid ? $"v{CanonicalSchemaVersion}:{Value}" : "INVALID";
}

/// <summary>
/// Tessellation and mesh-detail policy. Changing this alters GeometryMeshCacheKey alone,
/// never GeometryRequestDigest or ConstructedWorldIdentity.
/// </summary>
public sealed record MeshDetailPolicy(
    string ProfileName,
    int RotationSteps,
    double ChordToleranceMm,
    bool IncludeBoundaryEdges = true)
{
    public static MeshDetailPolicy Standard { get; } = new("standard", 48, 0.1, true);
    public static MeshDetailPolicy High { get; } = new("high", 96, 0.025, true);
    public static MeshDetailPolicy Audit { get; } = new("audit", 192, 0.006, true);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ProfileName))
            throw new ArgumentException("Mesh profile name is required.", nameof(ProfileName));
        if (RotationSteps < 8 || RotationSteps > 4096)
            throw new ArgumentOutOfRangeException(nameof(RotationSteps), "RotationSteps must be between 8 and 4096.");
        if (!double.IsFinite(ChordToleranceMm) || ChordToleranceMm <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(ChordToleranceMm), "ChordToleranceMm must be positive and finite.");
    }
}

/// <summary>
/// Cache key for immutable native meshes. Combines RequestDigest with exporter/toolkit/geometry build
/// revisions, scene contract version and MeshDetailPolicy.
/// </summary>
public sealed record GeometryMeshCacheKey(
    GeometryRequestDigest RequestDigest,
    int SceneContractVersion,
    string ExporterVersion,
    string GeometryBuildId,
    string ToolkitVersion,
    MeshDetailPolicy MeshDetail,
    string Key)
{
    public bool IsValid => RequestDigest.IsValid && !string.IsNullOrEmpty(Key);

    public static GeometryMeshCacheKey Create(
        GeometryRequestDigest requestDigest,
        MeshDetailPolicy meshDetail,
        string exporterVersion,
        string geometryBuildId,
        string toolkitVersion,
        int sceneContractVersion = SceneContractVersions.SceneContractVersion,
        string? nativeInputDigest = null)
    {
        ArgumentNullException.ThrowIfNull(meshDetail);
        meshDetail.Validate();

        if (!requestDigest.IsValid)
        {
            return new GeometryMeshCacheKey(
                requestDigest,
                sceneContractVersion,
                exporterVersion ?? string.Empty,
                geometryBuildId ?? string.Empty,
                toolkitVersion ?? string.Empty,
                meshDetail,
                string.Empty);
        }

        using var writer = new CanonicalByteWriter("MESH_CACHE_KEY", sceneContractVersion);
        writer.WriteInt32(requestDigest.CanonicalSchemaVersion);
        writer.WriteString(requestDigest.Value);
        writer.WriteInt32(sceneContractVersion);
        writer.WriteString((exporterVersion ?? string.Empty).Trim());
        writer.WriteString((geometryBuildId ?? string.Empty).Trim());
        writer.WriteString((toolkitVersion ?? string.Empty).Trim());
        writer.WriteString(meshDetail.ProfileName.Trim());
        writer.WriteInt32(meshDetail.RotationSteps);
        writer.WriteDouble(meshDetail.ChordToleranceMm, nameof(meshDetail.ChordToleranceMm));
        writer.WriteBool(meshDetail.IncludeBoundaryEdges);
        if (!string.IsNullOrEmpty(nativeInputDigest)) writer.WriteString(nativeInputDigest);

        return new GeometryMeshCacheKey(
            requestDigest,
            sceneContractVersion,
            (exporterVersion ?? string.Empty).Trim(),
            (geometryBuildId ?? string.Empty).Trim(),
            (toolkitVersion ?? string.Empty).Trim(),
            meshDetail,
            writer.ComputeSha256Hex());
    }
}

public enum GeometryCoverageStatus
{
    Unknown,
    Complete,
    Partial,
    Unsupported
}

public enum WorldIdentityComparisonKind
{
    Matched,
    UnknownIdentity,
    UnsupportedCoverage,
    IncompatibleBuild,
    PhysicalMismatch
}

public sealed record WorldIdentityMatchResult(
    WorldIdentityComparisonKind Kind,
    string Reason)
{
    public bool IsMatched => Kind == WorldIdentityComparisonKind.Matched;
}

/// <summary>
/// Built-world physical identity produced independently by the native geometry exporter (Stage 02)
/// and the native acquisition worker (Stage 02A) from the actually constructed Geant4 world and
/// active source emission region. Independent of mesh tessellation, camera, palette, seed or elapsed time.
/// </summary>
public sealed record ConstructedWorldIdentity(
    int DescriptorVersion,
    string PhysicalDigest,
    string GeometryBuildId,
    string ToolkitVersion,
    GeometryCoverageStatus Coverage,
    ImmutableArray<string> CoverageReasons)
{
    public bool IsKnown =>
        DescriptorVersion > 0 &&
        !string.IsNullOrWhiteSpace(PhysicalDigest) &&
        !string.IsNullOrWhiteSpace(GeometryBuildId) &&
        !string.IsNullOrWhiteSpace(ToolkitVersion) &&
        Coverage != GeometryCoverageStatus.Unknown;

    public bool CanProduceMatch => IsKnown && Coverage == GeometryCoverageStatus.Complete;

    public static ConstructedWorldIdentity Unknown(string? reason = null) => new(
        DescriptorVersion: 0,
        PhysicalDigest: string.Empty,
        GeometryBuildId: string.Empty,
        ToolkitVersion: string.Empty,
        Coverage: GeometryCoverageStatus.Unknown,
        CoverageReasons: string.IsNullOrWhiteSpace(reason)
            ? ImmutableArray.Create("No constructed-world identity was provided.")
            : ImmutableArray.Create(reason.Trim()));

    public static ConstructedWorldIdentity Unsupported(
        string geometryBuildId,
        string toolkitVersion,
        params string[] reasons) => new(
        DescriptorVersion: SceneContractVersions.WorldDescriptorVersion,
        PhysicalDigest: string.Empty,
        GeometryBuildId: geometryBuildId ?? string.Empty,
        ToolkitVersion: toolkitVersion ?? string.Empty,
        Coverage: GeometryCoverageStatus.Unsupported,
        CoverageReasons: reasons is { Length: > 0 }
            ? reasons.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToImmutableArray()
            : ImmutableArray.Create("Unsupported geometry or source configuration."));

    public WorldIdentityMatchResult CompareWith(ConstructedWorldIdentity? other)
    {
        if (other is null || Coverage == GeometryCoverageStatus.Unknown || other.Coverage == GeometryCoverageStatus.Unknown)
        {
            return new(WorldIdentityComparisonKind.UnknownIdentity,
                "Constructed-world identity is missing on either the scene or the event batch.");
        }

        if (Coverage is GeometryCoverageStatus.Partial or GeometryCoverageStatus.Unsupported ||
            other.Coverage is GeometryCoverageStatus.Partial or GeometryCoverageStatus.Unsupported)
        {
            string detail = string.Join("; ", CoverageReasons.Concat(other.CoverageReasons).Distinct());
            return new(WorldIdentityComparisonKind.UnsupportedCoverage,
                string.IsNullOrWhiteSpace(detail)
                    ? "Incomplete or unsupported geometry coverage cannot produce a verified match."
                    : $"Incomplete or unsupported coverage: {detail}");
        }

        if (!IsKnown || !other.IsKnown)
        {
            return new(WorldIdentityComparisonKind.UnknownIdentity,
                "Constructed-world identity fields are incomplete.");
        }

        if (DescriptorVersion != other.DescriptorVersion ||
            !string.Equals(GeometryBuildId, other.GeometryBuildId, StringComparison.Ordinal) ||
            !string.Equals(ToolkitVersion, other.ToolkitVersion, StringComparison.Ordinal))
        {
            return new(WorldIdentityComparisonKind.IncompatibleBuild,
                $"Build or descriptor mismatch (scene v{DescriptorVersion}/{GeometryBuildId}/{ToolkitVersion} vs batch v{other.DescriptorVersion}/{other.GeometryBuildId}/{other.ToolkitVersion}).");
        }

        if (!string.Equals(PhysicalDigest, other.PhysicalDigest, StringComparison.OrdinalIgnoreCase))
        {
            return new(WorldIdentityComparisonKind.PhysicalMismatch,
                "The recorded event batch was produced from a different constructed geometry or source region.");
        }

        return new(WorldIdentityComparisonKind.Matched,
            "Scene and event batch match the same constructed Geant4 world.");
    }
}

/// <summary>
/// Unique identity for one completed native trajectory/acquisition batch prior to any display flattening.
/// </summary>
public sealed record EventBatchIdentity(
    string BatchId,
    long SequenceNumber,
    long HistoryOffset,
    int RecordedEventCount,
    ConstructedWorldIdentity WorldIdentity,
    DateTimeOffset CapturedUtc)
{
    public static EventBatchIdentity CreateUnknown(
        long sequenceNumber,
        int recordedEventCount,
        string? batchId = null,
        string? reason = null) => new(
        BatchId: string.IsNullOrWhiteSpace(batchId) ? $"batch-{sequenceNumber}" : batchId.Trim(),
        SequenceNumber: sequenceNumber,
        HistoryOffset: 0,
        RecordedEventCount: Math.Max(0, recordedEventCount),
        WorldIdentity: ConstructedWorldIdentity.Unknown(reason),
        CapturedUtc: DateTimeOffset.UtcNow);
}

public enum SceneSourceKind
{
    NativeExport,
    LocalPreview,
    ClassicReference,
    Unavailable
}

public enum SceneTrustState
{
    DraftPreview,
    NativePreview,
    MatchedToRun,
    Pending,
    Stale,
    Partial,
    Unsupported,
    UnknownIdentity,
    Unmatched,
    Failed,
    Unavailable,
    Invalid
}

/// <summary>
/// Explicit provenance and trust contract governing what a viewport may display and claim.
/// </summary>
public sealed record SceneAvailabilityStatus(
    SceneTrustState State,
    SceneSourceKind Source,
    string Reason,
    ImmutableArray<string> AffectedPartKeys,
    ConstructedWorldIdentity? WorldIdentity = null)
{
    public bool AllowsProductionEventOverlay =>
        State == SceneTrustState.MatchedToRun &&
        Source == SceneSourceKind.NativeExport &&
        WorldIdentity?.CanProduceMatch == true;

    public bool AllowsMeshSectionComparison =>
        Source == SceneSourceKind.NativeExport &&
        State is SceneTrustState.NativePreview or SceneTrustState.MatchedToRun &&
        WorldIdentity?.CanProduceMatch == true;

    public bool RequiresVisibleStatusLabel =>
        State is SceneTrustState.DraftPreview or SceneTrustState.Pending or SceneTrustState.Stale
            or SceneTrustState.Partial or SceneTrustState.Unsupported
            or SceneTrustState.UnknownIdentity or SceneTrustState.Unmatched or SceneTrustState.Failed
            or SceneTrustState.Unavailable or SceneTrustState.Invalid;

    public static SceneAvailabilityStatus DraftPreview(string reason, params string[] affectedPartKeys) =>
        new(SceneTrustState.DraftPreview, SceneSourceKind.LocalPreview, reason,
            affectedPartKeys.ToImmutableArray());

    public static SceneAvailabilityStatus NativePreview(ConstructedWorldIdentity worldIdentity, string reason = "Complete native scene.") =>
        new(SceneTrustState.NativePreview, SceneSourceKind.NativeExport, reason,
            ImmutableArray<string>.Empty, worldIdentity);

    public static SceneAvailabilityStatus MatchedToRun(ConstructedWorldIdentity worldIdentity, string reason = "Scene matches the recorded Geant4 run.") =>
        new(SceneTrustState.MatchedToRun, SceneSourceKind.NativeExport, reason,
            ImmutableArray<string>.Empty, worldIdentity);

    public static SceneAvailabilityStatus UnknownIdentity(SceneSourceKind source, string reason = "Constructed-world identity is unavailable.") =>
        new(SceneTrustState.UnknownIdentity, source, reason, ImmutableArray<string>.Empty);

    public static SceneAvailabilityStatus Unmatched(SceneSourceKind source, string reason = "Scene does not match the recorded event batch.", ConstructedWorldIdentity? worldIdentity = null) =>
        new(SceneTrustState.Unmatched, source, reason, ImmutableArray<string>.Empty, worldIdentity);

    public static SceneAvailabilityStatus Pending(SceneSourceKind currentSource, string reason = "Geometry export in progress.") =>
        new(SceneTrustState.Pending, currentSource, reason, ImmutableArray<string>.Empty);

    public static SceneAvailabilityStatus Stale(SceneSourceKind currentSource, string reason = "Displayed scene is stale; awaiting updated geometry.") =>
        new(SceneTrustState.Stale, currentSource, reason, ImmutableArray<string>.Empty);

    public static SceneAvailabilityStatus Partial(SceneSourceKind source, string reason, params string[] affectedPartKeys) =>
        new(SceneTrustState.Partial, source, reason, affectedPartKeys.ToImmutableArray());

    public static SceneAvailabilityStatus Unsupported(SceneSourceKind source, string reason, params string[] affectedPartKeys) =>
        new(SceneTrustState.Unsupported, source, reason, affectedPartKeys.ToImmutableArray());

    public static SceneAvailabilityStatus Failed(string reason) =>
        new(SceneTrustState.Failed, SceneSourceKind.Unavailable, reason, ImmutableArray<string>.Empty);
}

public sealed record EventOverlayTrustEvaluation(
    SceneTrustState EffectiveState,
    bool RawInspectionAvailable,
    int TotalBatchCount,
    int MatchedBatchCount,
    int ExcludedBatchCount,
    ImmutableHashSet<string> EligibleBatchIds,
    ImmutableArray<string> ExclusionReasons)
{
    public bool CanRenderAnyEvents => MatchedBatchCount > 0 && EligibleBatchIds.Count > 0;
}

/// <summary>
/// Pure trust-state evaluator enforcing Architecture rules:
/// - Only complete native scenes with matching constructed-world identity can overlay production events.
/// - Draft previews, Classic references, pending/stale/partial/unsupported/failed scenes suppress production overlays.
/// - Raw inspection always remains available; mixed batches report excluded counts without relabeling history.
/// </summary>
public static class SceneTrustEvaluator
{
    public static EventOverlayTrustEvaluation EvaluateEventOverlay(
        SceneAvailabilityStatus sceneStatus,
        ImmutableArray<EventBatchIdentity> batches,
        bool isPureGeometryPreview = false)
    {
        ArgumentNullException.ThrowIfNull(sceneStatus);

        int total = batches.IsDefault ? 0 : batches.Length;
        bool rawAvailable = !isPureGeometryPreview && total > 0;

        if (isPureGeometryPreview)
        {
            return new EventOverlayTrustEvaluation(
                EffectiveState: sceneStatus.State,
                RawInspectionAvailable: false,
                TotalBatchCount: total,
                MatchedBatchCount: 0,
                ExcludedBatchCount: total,
                EligibleBatchIds: ImmutableHashSet<string>.Empty,
                ExclusionReasons: total > 0
                    ? ImmutableArray.Create("Pure geometry preview never overlays recorded events.")
                    : ImmutableArray<string>.Empty);
        }

        if (total == 0)
        {
            return new EventOverlayTrustEvaluation(
                EffectiveState: sceneStatus.State,
                RawInspectionAvailable: false,
                TotalBatchCount: 0,
                MatchedBatchCount: 0,
                ExcludedBatchCount: 0,
                EligibleBatchIds: ImmutableHashSet<string>.Empty,
                ExclusionReasons: ImmutableArray<string>.Empty);
        }

        if (sceneStatus.Source != SceneSourceKind.NativeExport)
        {
            string reason = sceneStatus.Source == SceneSourceKind.LocalPreview
                ? "Local draft preview cannot overlay production events."
                : sceneStatus.Source == SceneSourceKind.ClassicReference
                    ? "Classic reference renderer cannot inherit a native scene match label."
                    : "No native scene is available for event overlay.";
            return new EventOverlayTrustEvaluation(
                EffectiveState: sceneStatus.State,
                RawInspectionAvailable: rawAvailable,
                TotalBatchCount: total,
                MatchedBatchCount: 0,
                ExcludedBatchCount: total,
                EligibleBatchIds: ImmutableHashSet<string>.Empty,
                ExclusionReasons: ImmutableArray.Create(reason));
        }

        if (sceneStatus.State is SceneTrustState.Pending or SceneTrustState.Stale
            or SceneTrustState.Partial or SceneTrustState.Unsupported or SceneTrustState.Failed
            or SceneTrustState.Unavailable or SceneTrustState.Invalid)
        {
            return new EventOverlayTrustEvaluation(
                EffectiveState: sceneStatus.State,
                RawInspectionAvailable: rawAvailable,
                TotalBatchCount: total,
                MatchedBatchCount: 0,
                ExcludedBatchCount: total,
                EligibleBatchIds: ImmutableHashSet<string>.Empty,
                ExclusionReasons: ImmutableArray.Create(sceneStatus.Reason));
        }

        var sceneWorld = sceneStatus.WorldIdentity;
        if (sceneWorld is null || !sceneWorld.CanProduceMatch)
        {
            var state = sceneWorld?.Coverage is GeometryCoverageStatus.Partial or GeometryCoverageStatus.Unsupported
                ? SceneTrustState.Unsupported
                : SceneTrustState.UnknownIdentity;
            return new EventOverlayTrustEvaluation(
                EffectiveState: state,
                RawInspectionAvailable: rawAvailable,
                TotalBatchCount: total,
                MatchedBatchCount: 0,
                ExcludedBatchCount: total,
                EligibleBatchIds: ImmutableHashSet<string>.Empty,
                ExclusionReasons: ImmutableArray.Create("The active native scene lacks a complete constructed-world identity."));
        }

        var eligible = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var reasons = ImmutableArray.CreateBuilder<string>();
        bool sawUnknown = false;
        bool sawUnsupported = false;
        bool sawMismatch = false;
        var ambiguousIds = batches.GroupBy(batch => batch.BatchId, StringComparer.Ordinal)
            .Where(group => string.IsNullOrWhiteSpace(group.Key) || group.Count() > 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var batch in batches)
        {
            if (ambiguousIds.Contains(batch.BatchId))
            {
                sawMismatch = true;
                reasons.Add("A missing or repeated batch ID prevents a verified match.");
                continue;
            }
            var match = sceneWorld.CompareWith(batch.WorldIdentity);
            if (match.IsMatched)
            {
                eligible.Add(batch.BatchId);
            }
            else
            {
                reasons.Add($"{batch.BatchId}: {match.Reason}");
                switch (match.Kind)
                {
                    case WorldIdentityComparisonKind.UnknownIdentity: sawUnknown = true; break;
                    case WorldIdentityComparisonKind.UnsupportedCoverage: sawUnsupported = true; break;
                    default: sawMismatch = true; break;
                }
            }
        }

        int matched = eligible.Count;
        int excluded = total - matched;
        SceneTrustState effective = matched > 0
            ? SceneTrustState.MatchedToRun
            : sawUnsupported ? SceneTrustState.Unsupported
            : sawMismatch ? SceneTrustState.Unmatched
            : sawUnknown ? SceneTrustState.UnknownIdentity
            : SceneTrustState.Unmatched;

        return new EventOverlayTrustEvaluation(
            EffectiveState: effective,
            RawInspectionAvailable: rawAvailable,
            TotalBatchCount: total,
            MatchedBatchCount: matched,
            ExcludedBatchCount: excluded,
            EligibleBatchIds: eligible.ToImmutable(),
            ExclusionReasons: reasons.ToImmutable());
    }
}
