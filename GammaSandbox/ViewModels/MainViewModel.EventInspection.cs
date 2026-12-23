using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using GammaSandbox.Models;
using GammaSandbox.Scene;

namespace GammaSandbox.ViewModels;

// A display list is published in one change. Its identity and the selected event
// identify the path cache. Track selection and visibility only affect drawing.
public partial class MainViewModel
{
    private List<EventTrajectory> _rawTrajectories = [];
    private EventTrajectory? _selectedTrajectoryEvent;
    private TrackTrajectory? _selectedTrack;
    private bool _eventDetailsOpen, _filterInteractingOnly;
    private bool _showGammas = true, _showElectrons = true, _showPositrons = true,
        _showAlphas = true, _showHits = true, _showSourcePoints = true;

    public IReadOnlyList<EventTrajectory> RawTrajectories => _rawTrajectories;
    public EventDataSnapshot RecordedEvents { get; private set; } = EventDataSnapshot.Empty;
    public ObservableCollection<EventTrajectory> Trajectories { get; private set; } = [];
    public bool HasTrajectories => _rawTrajectories.Count > 0;
    public int MatchingEventCount => Math.Max(0, Trajectories.Count - 1);
    public bool CanNavigateEvents => MatchingEventCount > 0;
    public bool ShowAllTrajectories
    {
        get => SelectedTrajectoryEvent?.IsAllEvents == true;
        set { if (value && CanNavigateEvents) SelectedTrajectoryEvent = EventTrajectory.AllEventsSentinel; }
    }

    private const string NoEventsHint = "Use Trace new to record events for inspection.";
    private string RecordedCount => _rawTrajectories.Count == 1 ? "1 recorded event" : $"{_rawTrajectories.Count:N0} recorded events";
    public string TrajectorySummaryText => !HasTrajectories ? "No recorded events"
        : !FilterInteractingOnly ? RecordedCount
        : $"{MatchingEventCount:N0} of {RecordedCount} {(MatchingEventCount == 1 ? "matches" : "match")}";
    public string TraceHint => HasTrajectories ? "Replaces tracks · MCA unchanged" : "Independent of MCA";
    public string EventPlaceholder => HasTrajectories ? "No matching events" : "No recorded events";
    public string SelectedTrajectoryDisplayName => SelectedTrajectoryEvent?.DisplayName ?? EventPlaceholder;
    public string AggregateDetails { get; private set; } = NoEventsHint;
    internal string OverlaySummary { get; private set; } = "";
    internal static SceneAvailabilityStatus ClassicEventScene { get; } =
        SceneAvailabilityStatus.UnknownIdentity(SceneSourceKind.ClassicReference,
            "Classic reference has no verified geometry identity. Use GPU or Software 3D to overlay recorded tracks.");
    private SceneAvailabilityStatus _eventViewportScene = ClassicEventScene;
    private EventOverlayTrustEvaluation? _nativeEventOverlay;
    internal EventOverlayTrustEvaluation EventViewportOverlay => _nativeEventOverlay ?? ClassicOverlay;
    private ImmutableEventRecord? SelectedRecordedEvent => IsSingleEvent
        ? RecordedEvents.AllEvents.FirstOrDefault(e => e.DisplayEventId == SelectedTrajectoryEvent!.EventId) : null;
    internal bool EventViewportSelectionEligible => EventViewportOverlay.CanRenderAnyEvents &&
        (ShowAllTrajectories || SelectedRecordedEvent is { } evt && EventViewportOverlay.EligibleBatchIds.Contains(evt.BatchId));

    public string EventGeometryStatus
    {
        get
        {
            if (!HasTrajectories) return "";
            if (SelectedRecordedEvent is { } selected)
            {
                var identity = RecordedEvents.Batches.First(batch => batch.Identity.BatchId == selected.BatchId).Identity;
                string reason = _eventViewportScene.WorldIdentity is { } world
                    ? world.CompareWith(identity.WorldIdentity).Reason
                    : _eventViewportScene.Reason;
                return $"Native event #{selected.NativeEventId} · batch {identity.SequenceNumber} · {reason}";
            }
            var overlay = EventViewportOverlay;
            if (overlay.CanRenderAnyEvents)
                return overlay.ExcludedBatchCount > 0
                    ? $"{overlay.MatchedBatchCount} of {overlay.TotalBatchCount} batches match. {overlay.ExcludedBatchCount} excluded."
                    : "Recorded batches match the native geometry.";
            bool native = _eventViewportScene.Source == SceneSourceKind.NativeExport;
            return $"Tracks hidden. {(native ? overlay.ExclusionReasons.FirstOrDefault() ?? _eventViewportScene.Reason : _eventViewportScene.Reason)}";
        }
    }

    internal EventOverlayTrustEvaluation ClassicOverlay { get; private set; } =
        SceneTrustEvaluator.EvaluateEventOverlay(ClassicEventScene, ImmutableArray<EventBatchIdentity>.Empty);

    internal void SetEventViewportScene(SceneAvailabilityStatus status)
    {
        if (_eventViewportScene == status) return;
        _eventViewportScene = status;
        EvaluateNativeEventOverlay();
        OnPropertyChanged(nameof(EventGeometryStatus));
    }

    private void EvaluateNativeEventOverlay() => _nativeEventOverlay = _eventViewportScene == ClassicEventScene ? null :
        SceneTrustEvaluator.EvaluateEventOverlay(_eventViewportScene, RecordedEvents.BatchIdentities);

    public bool EventDetailsOpen
    {
        get => _eventDetailsOpen;
        set { if (SetField(ref _eventDetailsOpen, value) && !value) SelectedTrack = null; }
    }

    public EventTrajectory? SelectedTrajectoryEvent
    {
        get => _selectedTrajectoryEvent;
        set
        {
            // A selector can briefly send null while its items are being replaced.
            if (value == null && CanNavigateEvents || value != null && !Trajectories.Contains(value)) return;
            if (!SetField(ref _selectedTrajectoryEvent, value)) return;
            SelectedTrack = null;
            NotifyEventSelection();
        }
    }

    public bool IsSingleEvent => SelectedTrajectoryEvent is { IsAllEvents: false };
    public string EventHeading => IsSingleEvent ? $"Event #{SelectedTrajectoryEvent!.EventId}"
        : ShowAllTrajectories ? "All events · overlay" : EventPlaceholder;
    public string EventDeposit => IsSingleEvent ? $"{SelectedTrajectoryEvent!.TotalEdepKeV:G} keV in detector" : "";
    public string TrackHeading => SelectedTrajectoryEvent?.Tracks is { Count: > 0 } tracks
        ? $"Tracks ({tracks.Count:N0})" : "No recorded tracks";

    public TrackTrajectory? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            if (value != null && (!IsSingleEvent || !SelectedTrajectoryEvent!.Tracks.Contains(value))) return;
            if (!SetField(ref _selectedTrack, value)) return;
            OnPropertyChanged(nameof(HasSelectedTrack));
            OnPropertyChanged(nameof(StepHeading));
            OnPropertyChanged(nameof(TrackNotice));
            TrajectoriesChanged?.Invoke();
        }
    }

    public bool HasSelectedTrack => SelectedTrack != null;
    public string StepHeading => SelectedTrajectoryEvent?.Tracks.Count == 0 ? ""
        : SelectedTrack == null ? "Select a track to inspect its steps"
        : SelectedTrack.Steps is { Count: > 0 } steps ? $"Steps for track {SelectedTrack.TrackId} · {steps.Count:N0} points"
        : $"Track {SelectedTrack.TrackId} · No steps recorded";
    public string TrackNotice => SelectedTrack is not { } track ? ""
        : track.Steps is not { Count: >= 2 } ? "Too few points to draw a path"
        : TrajectoryParticles.Classify(track.Particle) is not { } kind ? "No path for this particle type"
        : !IsVisible(kind) ? "Hidden by particle filters" : "Selected for inspection";
    public bool AllParticlesHidden => !ShowGammas && !ShowElectrons && !ShowPositrons && !ShowAlphas;

    private void NotifyEventSelection()
    {
        OnPropertyChanged(nameof(SelectedTrajectoryDisplayName));
        OnPropertyChanged(nameof(ShowAllTrajectories));
        OnPropertyChanged(nameof(IsSingleEvent));
        OnPropertyChanged(nameof(EventHeading));
        OnPropertyChanged(nameof(EventDeposit));
        OnPropertyChanged(nameof(TrackHeading));
        OnPropertyChanged(nameof(StepHeading));
        OnPropertyChanged(nameof(EventGeometryStatus));
        TrajectoriesChanged?.Invoke();
    }

    public void PopulateTrajectories(List<EventTrajectory>? trajectories) =>
        ApplyLegacyTrajectories(trajectories, append: false);

    public void AppendTrajectories(List<EventTrajectory>? trajectories) =>
        ApplyLegacyTrajectories(trajectories, append: true);

    private void ApplyLegacyTrajectories(List<EventTrajectory>? trajectories, bool append)
    {
        var events = trajectories?.Where(evt => evt is { IsAllEvents: false }).ToList() ?? [];
        var batch = events.Count == 0 ? null : EventSnapshotBuilder.CreateBatch(events,
            EventBatchIdentity.CreateUnknown(RecordedEvents.Revision + 1, events.Count, Guid.NewGuid().ToString("N")));
        PublishTrajectoryBatch(events, batch, append);
    }

    internal void ApplyRecordedTrace(ImmutableEventBatch? batch, bool append)
    {
        List<EventTrajectory> events = batch?.Events.Select(evt => new EventTrajectory
        {
            EventId = evt.NativeEventId,
            TotalEdepKeV = evt.TotalEdepKeV,
            Tracks = evt.Tracks.Select(track => new TrackTrajectory
            {
                TrackId = track.TrackId,
                ParentId = track.ParentId,
                Particle = track.Particle,
                Charge = track.Charge,
                InitialEnergyKeV = track.InitialEnergyKeV,
                Steps = track.Steps.Select(step => new TrajectoryStep
                {
                    X = step.XMm, Y = step.YMm, Z = step.ZMm,
                    EdepKeV = step.EdepKeV, Process = step.Process, Volume = step.Volume
                }).ToList()
            }).ToList()
        }).ToList() ?? [];
        PublishTrajectoryBatch(events, batch, append);
    }

    private void PublishTrajectoryBatch(List<EventTrajectory> events, ImmutableEventBatch? batch, bool append)
    {
        if (append && events.Count == 0) return;

        var batches = append ? RecordedEvents.Batches : ImmutableArray<ImmutableEventBatch>.Empty;
        var raw = append ? new List<EventTrajectory>(_rawTrajectories) : [];
        if (batch is { Events.IsEmpty: false })
        {
            if (batches.Any(existing => existing.Identity.BatchId == batch.Identity.BatchId)) return;
            if (append)
            {
                long last = raw.Count == 0 ? 0 : raw.Max(evt => evt.EventId);
                var records = ImmutableArray.CreateBuilder<ImmutableEventRecord>(events.Count);
                for (int i = 0; i < events.Count; ++i)
                {
                    var evt = events[i];
                    raw.Add(new EventTrajectory { EventId = ++last, TotalEdepKeV = evt.TotalEdepKeV, Tracks = evt.Tracks });
                    records.Add(batch.Events[i] with { DisplayEventId = last });
                }
                batch = batch with { Events = records.MoveToImmutable() };
            }
            else raw.AddRange(events);

            batches = batches.Add(batch);
        }

        RecordedEvents = EventSnapshotBuilder.FromBatches(RecordedEvents.Revision + 1, batches);
        ClassicOverlay = SceneTrustEvaluator.EvaluateEventOverlay(ClassicEventScene, RecordedEvents.BatchIdentities);
        EvaluateNativeEventOverlay();
        _rawTrajectories = raw;
        OnPropertyChanged(nameof(RecordedEvents));
        UpdateTrajectoryDisplayList();
    }

    public void ClearTrajectories() => PopulateTrajectories(null);

    public bool FilterInteractingOnly
    {
        get => _filterInteractingOnly;
        set { if (SetField(ref _filterInteractingOnly, value)) UpdateTrajectoryDisplayList(); }
    }

    private void UpdateTrajectoryDisplayList()
    {
        var display = new ObservableCollection<EventTrajectory>();
        int interacting = 0, tracks = 0;
        double deposit = 0;
        foreach (var evt in _rawTrajectories)
        {
            if (evt.TotalEdepKeV > 0) interacting++;
            else if (FilterInteractingOnly) continue;
            if (display.Count == 0) display.Add(EventTrajectory.AllEventsSentinel);
            display.Add(evt);
            tracks += evt.Tracks.Count;
            deposit += evt.TotalEdepKeV;
        }

        Trajectories = display;
        OverlaySummary = (MatchingEventCount == 1 ? "1 event" : $"{MatchingEventCount:N0} events")
            + (tracks == 1 ? " · 1 track" : $" · {tracks:N0} tracks");
        AggregateDetails = !HasTrajectories ? NoEventsHint
            : !CanNavigateEvents ? "No recorded event deposited energy in the detector. Reset filters to see all events."
            : $"{OverlaySummary}\n{interacting:N0} with detector energy deposition\n{deposit:G7} keV total in detector";
        if (_selectedTrajectoryEvent == null || !display.Contains(_selectedTrajectoryEvent))
        {
            _selectedTrajectoryEvent = display.FirstOrDefault();
            SelectedTrack = null;
        }
        OnPropertyChanged(nameof(Trajectories));
        OnPropertyChanged(nameof(SelectedTrajectoryEvent));
        OnPropertyChanged(nameof(RawTrajectories));
        OnPropertyChanged(nameof(HasTrajectories));
        OnPropertyChanged(nameof(CanClearTracks));
        OnPropertyChanged(nameof(CanNavigateEvents));
        OnPropertyChanged(nameof(MatchingEventCount));
        OnPropertyChanged(nameof(TrajectorySummaryText));
        OnPropertyChanged(nameof(TraceHint));
        OnPropertyChanged(nameof(EventPlaceholder));
        OnPropertyChanged(nameof(AggregateDetails));
        NotifyEventSelection();
    }

    public void SelectPreviousTrajectory() => NavigateEvent(-1);
    public void SelectNextTrajectory() => NavigateEvent(1);

    private void NavigateEvent(int delta)
    {
        if (!CanNavigateEvents) return;
        int current = Trajectories.IndexOf(SelectedTrajectoryEvent!);
        SelectedTrajectoryEvent = Trajectories[(current + delta + Trajectories.Count) % Trajectories.Count];
    }

    public bool ShowGammas { get => _showGammas; set => SetVisibility(ref _showGammas, value); }
    public bool ShowElectrons { get => _showElectrons; set => SetVisibility(ref _showElectrons, value); }
    public bool ShowPositrons { get => _showPositrons; set => SetVisibility(ref _showPositrons, value); }
    public bool ShowAlphas { get => _showAlphas; set => SetVisibility(ref _showAlphas, value); }
    public bool ShowHits { get => _showHits; set => SetVisibility(ref _showHits, value); }
    public bool ShowSourcePoints { get => _showSourcePoints; set => SetVisibility(ref _showSourcePoints, value); }

    internal bool IsVisible(ParticleKind kind) => kind switch
    {
        ParticleKind.Gamma => ShowGammas,
        ParticleKind.Electron => ShowElectrons,
        ParticleKind.Positron => ShowPositrons,
        ParticleKind.AlphaOrIon => ShowAlphas,
        _ => false
    };

    private void SetVisibility(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        if (!SetField(ref field, value, name)) return;
        OnPropertyChanged(nameof(AllParticlesHidden));
        OnPropertyChanged(nameof(TrackNotice));
        TrajectoriesChanged?.Invoke();
    }

    public void ResetEventFilters()
    {
        FilterInteractingOnly = false;
        ShowGammas = ShowElectrons = ShowPositrons = ShowAlphas = ShowHits = ShowSourcePoints = true;
    }
}

internal enum ParticleKind : byte { Gamma, Electron, Positron, AlphaOrIon }

internal static class TrajectoryParticles
{
    internal static bool IsNeutrino(string particle) =>
        particle.StartsWith("nu_", StringComparison.Ordinal) ||
        particle.StartsWith("anti_nu_", StringComparison.Ordinal) ||
        particle.EndsWith("_nu", StringComparison.Ordinal) ||
        particle.Contains("neutrino", StringComparison.Ordinal);

    internal static ParticleKind? Classify(string particle) => particle switch
    {
        "gamma" => ParticleKind.Gamma,
        "e-" => ParticleKind.Electron,
        "e+" => ParticleKind.Positron,
        "alpha" => ParticleKind.AlphaOrIon,
        _ when particle.StartsWith("GenericIon", StringComparison.Ordinal) ||
               particle.Length >= 2 && char.IsUpper(particle[0]) && particle.Any(char.IsDigit) => ParticleKind.AlphaOrIon,
        _ => null
    };
}
