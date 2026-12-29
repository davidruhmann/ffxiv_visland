using Dalamud.Interface.Components;
using Dalamud.Game;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using visland.Helpers;

namespace visland.Workshop;

public unsafe class WorkshopOCImport {
    public WorkshopSolver.Recs Recommendations = new();

    private readonly WorkshopConfig _config;
    private readonly WorkshopSeasonDB _seasonDB;
    private readonly ExcelSheet<MJICraftworksObject> _craftSheet;
    private readonly List<string> _botNames;
    private readonly ClipboardParser _parser;
    private readonly ScheduleApplier _applier = new();
    private readonly FavourReader _favourReader;
    private int _loadedSeason;
    private bool _loadedNextWeek;
    private NextWeekFavourPlanner.Plan? _nextWeekPlan;
    private IEnumerator<bool>? _operation;
    private long _operationDeadline;
    private long _nextWeekPlanWeek;
    private string? _nextWeekStatus;
    private bool _applyingNextWeekPlan;
    private bool _waitingForFavours;
    private bool _silent;
    internal static bool IsBusy { get; private set; }

    private void WithFavours(System.Action action, bool silent = false) {
        StartOperation(WaitForFavours(action));
        _waitingForFavours = true;
        _silent = silent;
    }

    private IEnumerable<bool> WaitForFavours(System.Action action) {
        if (!_favourReader.DemandAndFavoursReady()) {
            WorkshopUtils.RequestDemandFavours();
            while (!_favourReader.DemandAndFavoursReady())
                yield return false;
        }
        action();
    }

    public WorkshopOCImport() {
        _config = Service.Config.Get<WorkshopConfig>();
        _seasonDB = new WorkshopSeasonDB();
        _craftSheet = MJICraftworksObject.Get();
        _botNames = [.. _craftSheet.Select(r => OSCHandler.OfficialNameToBotName(Item.GetRow(r.Item.RowId)!.Value.WithLanguage(ClientLanguage.English).Name.ExtractText()))];
        _parser = new(_craftSheet, _botNames);
        _favourReader = new(_botNames);
    }

    public void Update(bool agendaOpen) {
        if (_operation == null)
            return;
        if (!agendaOpen) {
            if (!_waitingForFavours)
                _nextWeekStatus = Localization.GetText(LocalizationKeys.NextWeek.WorkshopClosed);
            CancelOperation();
            return;
        }
        try {
            if (Environment.TickCount64 >= _operationDeadline)
                throw new InvalidOperationException(_waitingForFavours
                    ? Localization.GetText(LocalizationKeys.Common.OperationTimedOut)
                    : _applyingNextWeekPlan
                    ? Localization.GetText(LocalizationKeys.NextWeek.CheckTimeout)
                    : Localization.GetText(LocalizationKeys.NextWeek.ReadTimeout));
            if (_operation.MoveNext())
                return;
        }
        catch (Exception ex) when (_waitingForFavours) {
            ReportError(ex.Message, _silent);
        }
        catch (InvalidOperationException ex) {
            _nextWeekStatus = ex.Message;
            Service.Log.Warning($"Next-week favour {(_applyingNextWeekPlan ? "application" : "planning")}: {ex.Message}");
        }
        catch (Exception ex) {
            _nextWeekStatus = ex.Message;
            Service.Log.Error(ex, "Unexpected error in next-week favour operation");
        }
        CancelOperation();
    }

    public void CancelOperation() {
        IsBusy = false;
        _waitingForFavours = false;
        _operation?.Dispose();
        _operation = null;
    }

    public void Draw() {
        using var globalDisable = ImRaii.Disabled(IsBusy);

        var thisSeason = _seasonDB.CurrentSeason(false);
        var nextSeason = _seasonDB.CurrentSeason(true);
        ImGui.TextUnformatted($"Archive seasons {_seasonDB.RangeStart}-{_seasonDB.RangeEnd} (cycle {_seasonDB.CycleLength})");
        ImGui.TextUnformatted($"This week → Season {thisSeason}" + (_seasonDB.TryGet(thisSeason, out var cur) ? $" ({cur.Date})" : " (missing)"));
        ImGui.TextUnformatted($"Next week → Season {nextSeason}" + (_seasonDB.TryGet(nextSeason, out var nxt) ? $" ({nxt.Date})" : " (missing)"));

        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Workshop.LoadThisWeek, "Load This Week")))
            LoadSeasonRecs(false);
        ImGui.SameLine();
        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Workshop.LoadNextWeek, "Load Next Week")))
            LoadSeasonRecs(true);
        ImGuiComponents.HelpMarker(Localization.GetText(LocalizationKeys.Workshop.LoadArchiveHelp));

        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Workshop.ImportRecommendationsFromClipboard, "Import Recommendations From Clipboard")))
            ImportRecsFromClipboard(false);
        ImGuiComponents.HelpMarker(Localization.GetText(LocalizationKeys.Workshop.ClipboardImportHelp));

        DrawNextWeekFavourPlanner();
        if (_nextWeekPlan != null)
            return;

        if (Recommendations.Empty)
            return;

        if (_loadedSeason != 0)
            ImGui.TextUnformatted($"Loaded season {_loadedSeason}" + (_loadedNextWeek ? " (next week)" : " (this week)"));

        ImGui.Separator();

        if (_config.UseFavourSolver) {
            ImGui.TextUnformatted(Localization.GetText(LocalizationKeys.Workshop.AdvancedFavourOverrides));
            ImGuiComponents.HelpMarker(Localization.GetText(LocalizationKeys.Workshop.ManualOverrideHelp));

            ImGui.TextV(Localization.GetText(LocalizationKeys.Workshop.Override4thWorkshopWithFavours));
            ImGui.SameLine();
            if (ImGui.Button($"This Week##4th"))
                OverrideSideRecsLastWorkshopSolver(false);
            ImGui.SameLine();
            if (ImGui.Button($"Next Week##4th"))
                OverrideSideRecsLastWorkshopSolver(true);

            ImGui.TextV(Localization.GetText(LocalizationKeys.Workshop.OverrideClosestWorkshopsWithFavours));
            ImGui.SameLine();
            if (ImGui.Button($"This Week##asap"))
                OverrideSideRecsAsapSolver(false);
            ImGui.SameLine();
            if (ImGui.Button($"Next Week##asap"))
                OverrideSideRecsAsapSolver(true);

            if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Workshop.Override4thWorkshopFromClipboard, "Override 4th workshop from clipboard")))
                OverrideSideRecsLastWorkshopClipboard();
            if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Workshop.OverrideClosestWorkshopsFromClipboard, "Override closest workshops from clipboard")))
                OverrideSideRecsAsapClipboard();

            if (ImGuiComponents.IconButtonWithText(Dalamud.Interface.FontAwesomeIcon.Clipboard, "Copy /favors (this week)")) {
                try {
                    ImGui.SetClipboardText(_favourReader.CreateFavourRequestCommand(false));
                }
                catch (Exception ex) {
                    ReportError(ex.Message);
                }
            }
            ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(Dalamud.Interface.FontAwesomeIcon.Clipboard, "Copy /favors (next week)")) {
                try {
                    ImGui.SetClipboardText(_favourReader.CreateFavourRequestCommand(true));
                }
                catch (Exception ex) {
                    ReportError(ex.Message);
                }
            }

            ImGui.Separator();
        }

        ImGui.TextV(Localization.GetText(LocalizationKeys.Workshop.SetSchedule));
        ImGui.SameLine();
        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Common.ThisWeek, "This Week")))
            ApplyRecommendations(false);
        ImGui.SameLine();
        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.Common.NextWeek, "Next Week")))
            ApplyRecommendations(true);
        ImGui.SameLine();
        var ignoreFourth = _applier.IgnoreFourthWorkshop;
        if (ImGui.Checkbox(Localization.GetLabel(LocalizationKeys.Workshop.Ignore4thWorkshop, "Ignore 4th Workshop"), ref ignoreFourth))
            _applier.IgnoreFourthWorkshop = ignoreFourth;
        ImGui.Separator();

        DrawCycleRecommendations();
    }

    public void ImportRecsFromClipboard(bool silent) {
        try {
            var data = AgentMJICraftSchedule.Instance()->Data;
            var parsed = _parser.ParseRecs(ImGui.GetClipboardText(), data->CycleInProgress);
            Recommendations = RecalculateUnlockedRecipes(parsed, notify: !silent);
            _loadedSeason = 0;
            _loadedNextWeek = false;
            _nextWeekPlan = null;
            _nextWeekStatus = null;
        }
        catch (Exception ex) {
            ReportError($"Error: {ex.Message}", silent);
        }
    }

    public void LoadSeasonRecs(bool nextWeek, bool silent = false) {
        try {
            if (_config.FavourMode == FavourMode.None) {
                ApplySeason(nextWeek, null);
                return;
            }

            WithFavours(() => ApplySeason(nextWeek, _favourReader.ReadFavourState(nextWeek, includeScheduled: false)), silent);
        }
        catch (Exception ex) {
            ReportError($"Error: {ex.Message}", silent);
        }
    }

    private void ApplySeason(bool nextWeek, WorkshopSolver.FavourState? favours) {
        var season = _seasonDB.CurrentSeason(nextWeek);
        var baseRecs = RecalculateUnlockedRecipes(_seasonDB.BuildRecs(season), nextWeek);
        var agent = AgentMJICraftSchedule.Instance();
        if (agent == null || agent->Data == null)
            throw new InvalidOperationException("Workshop schedule data is not available.");
        Recommendations = favours == null || _config.FavourMode == FavourMode.None
            ? baseRecs
            : FavourIntegration.Apply(baseRecs, _config.FavourMode, favours.Value, _craftSheet, _seasonDB.RestCycles(season),
                nextWeek ? 0 : agent->Data->CycleInProgress + 1, nextWeek ? 0 : agent->Data->HourSinceCycleStart);
        _loadedSeason = season;
        _loadedNextWeek = nextWeek;
        _nextWeekPlan = null;
        _nextWeekStatus = null;
        Service.Log.Info($"Loaded workshop season {season} (favour mode {_config.FavourMode})");
    }

    private void DrawNextWeekFavourPlanner() {
        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.NextWeek.Plan))) {
            _nextWeekPlan = null;
            _nextWeekStatus = Localization.GetText(LocalizationKeys.NextWeek.Reading);
            StartOperation(PlanNextWeekFavours());
        }
        ImGuiComponents.HelpMarker(Localization.GetText(LocalizationKeys.NextWeek.PlanHelp));
        if (_nextWeekStatus != null)
            ImGui.TextWrapped(_nextWeekStatus);
        if (_nextWeekPlan is not { } plan)
            return;

        for (var i = 0; i < plan.FavourIds.Length; ++i) {
            var target = FavourIntegration.FavourTargets[i];
            var projected = plan.Projected[i];
            var text = Localization.FormatText(LocalizationKeys.NextWeek.Projection, CraftName(plan.FavourIds[i]), projected, target);
            if (projected < target)
                text += Localization.FormatText(LocalizationKeys.NextWeek.Shortfall, target - projected);
            ImGui.TextUnformatted(text);
        }
        ImGui.TextWrapped(Localization.GetText(LocalizationKeys.NextWeek.ApplyHelp));

        using (ImRaii.Disabled(!plan.Complete || _nextWeekPlanWeek != WorkshopUtils.CurrentWeek().index)) {
            if (ImGui.Button(Localization.GetLabel(LocalizationKeys.NextWeek.Apply))) {
                _nextWeekStatus = Localization.GetText(LocalizationKeys.NextWeek.Checking);
                StartOperation(ApplyNextWeekPlan(plan), applying: true);
            }
        }
        ImGui.SameLine();
        if (ImGui.Button(Localization.GetLabel(LocalizationKeys.NextWeek.ClosePreview))) {
            _nextWeekPlan = null;
            _nextWeekStatus = null;
            return;
        }
        DrawNextWeekChanges(plan);
    }

    private void StartOperation(IEnumerable<bool> operation, bool applying = false) {
        _applyingNextWeekPlan = applying;
        _operationDeadline = Environment.TickCount64 + 20_000;
        _operation = operation.GetEnumerator();
        IsBusy = true;
    }

    private IEnumerable<bool> PlanNextWeekFavours() {
        if (WorkshopUtils.GetMaxWorkshops() != 4)
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.FourRequired));

        var week = WorkshopUtils.CurrentWeek().index;
        var imported = _loadedSeason == 0 && !Recommendations.Empty;
        var source = imported ? Recommendations : RecalculateUnlockedRecipes(_seasonDB.BuildRecs(_seasonDB.CurrentSeason(true)), true);
        _favourReader.RequestFavoursIfNeeded();
        while (!_favourReader.IsReady())
            yield return false;
        if (WorkshopUtils.CurrentWeek().index != week)
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.WeekChanged));

        // Credit the schedule that will actually be applied, rather than the game's existing
        // scheduled totals, which could count a different plan or count matching entries twice.
        var favours = _favourReader.ReadFavourState(nextWeek: true, includeScheduled: false);
        var rank = WorkshopUtils.GetIslandRank();
        var rows = _craftSheet.Where(r => r.RowId != 0 && r.CraftingTime is 4 or 6 or 8 && r.LevelReq <= rank).ToDictionary(r => r.RowId);
        for (var i = 0; i < favours.CraftObjectIds.Length; ++i) {
            if (!rows.TryGetValue(favours.CraftObjectIds[i], out var row) || row.CraftingTime != 4 + 2 * i)
                throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.InvalidRequests));
        }
        var crafts = rows.ToDictionary(r => r.Key,
            r => new NextWeekFavourPlanner.Craft(r.Key, r.Value.CraftingTime, r.Value.Value * favours.Popularity.Multiplier(r.Key)));
        var planner = new NextWeekFavourPlanner(crafts, (a, b) => WorkshopSolver.IsLinked(rows[a], rows[b]), favours.CraftObjectIds);
        _nextWeekPlan = planner.Build(source, favours.CompletedCounts, reserveFourth: imported);
        _nextWeekPlanWeek = week;
        _nextWeekStatus = imported
            ? Localization.GetText(LocalizationKeys.NextWeek.ClipboardSource)
            : Localization.GetText(LocalizationKeys.NextWeek.ArchiveSource);
    }

    private IEnumerable<bool> ApplyNextWeekPlan(NextWeekFavourPlanner.Plan plan) {
        if (_nextWeekPlanWeek != WorkshopUtils.CurrentWeek().index
            || !_favourReader.ReadFavourState(nextWeek: true, includeScheduled: false).CraftObjectIds.SequenceEqual(plan.FavourIds))
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.RequestsChanged));
        foreach (var step in NextWeekScheduleApplier.Apply(plan.Schedule, id => _craftSheet.GetRow(id).CraftingTime,
            cycle => _nextWeekStatus = Localization.FormatText(LocalizationKeys.NextWeek.CheckingCycle, cycle)))
            yield return step;
        _nextWeekStatus = Localization.GetText(LocalizationKeys.NextWeek.Submitted);
    }

    private void DrawNextWeekChanges(NextWeekFavourPlanner.Plan plan) {
        using var details = ImRaii.Child("NextWeekFavourDetails");
        foreach (var ((cycle, day), (_, originalDay)) in plan.Schedule.Enumerate().Zip(plan.Original.Enumerate())) {
            for (var workshop = 2; workshop < 4; ++workshop) {
                var original = originalDay.Workshops[workshop].Slots;
                var proposed = day.Workshops[workshop].Slots;
                if (workshop == 2 && original.SequenceEqual(proposed))
                    continue;

                ImGui.Separator();
                ImGui.TextUnformatted(Localization.FormatText(LocalizationKeys.NextWeek.CycleWorkshop, cycle, workshop + 1));
                foreach (var slot in original.Except(proposed))
                    DrawChange(slot, Localization.GetText(LocalizationKeys.NextWeek.Remove));
                foreach (var slot in proposed)
                    DrawChange(slot, original.Contains(slot) ? Localization.GetText(LocalizationKeys.NextWeek.Keep) : Localization.GetText(LocalizationKeys.NextWeek.Add));
            }
        }
    }

    private void DrawChange(WorkshopSolver.SlotRec slot, string change) {
        var duration = _craftSheet.GetRow(slot.CraftObjectId).CraftingTime;
        ImGui.TextUnformatted(Localization.FormatText(LocalizationKeys.NextWeek.SlotChange,
            change, slot.Slot, CraftName(slot.CraftObjectId), duration));
    }

    private string CraftName(uint id) => _craftSheet.GetRow(id).Item.Value.Name.ToString();

    private void DrawCycleRecommendations() {
        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.NoKeepColumnsVisible;
        var maxWorkshops = WorkshopUtils.GetMaxWorkshops();

        using var scrollSection = ImRaii.Child("ScrollableSection");
        foreach ((var c, var r) in Recommendations.Enumerate()) {
            ImGui.TextV($"Cycle {c}:");
            ImGui.SameLine();
            if (ImGui.Button($"Set on Active Cycle##{c}"))
                _applier.ApplyRecommendationToCurrentCycle(r);

            var workshops = r.Enumerate(maxWorkshops, _applier.IgnoreFourthWorkshop).ToArray();
            if (workshops.Length == 0) continue;
            using var outerTable = ImRaii.Table($"table_{c}", workshops.Length, tableFlags);
            if (outerTable) {
                for (var i = 0; i < workshops.Length; ++i)
                    ImGui.TableSetupColumn($"Workshop {workshops[i].workshop + 1}");
                ImGui.TableHeadersRow();

                ImGui.TableNextRow();
                for (var i = 0; i < workshops.Length; ++i) {
                    ImGui.TableNextColumn();
                    using var innerTable = ImRaii.Table($"table_{c}_{i}", 2, tableFlags);
                    if (innerTable) {
                        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed);
                        foreach (var rec in workshops[i].rec.Slots) {
                            ImGui.TableNextRow();

                            ImGui.TableNextColumn();
                            var iconSize = ImGui.GetTextLineHeight() * 1.5f;
                            var iconSizeVec = new Vector2(iconSize, iconSize);
                            var craftworkItemIcon = _craftSheet.GetRow(rec.CraftObjectId)!.Item.Value!.Icon;
                            ImGui.Image(Service.TextureProvider.GetFromGameIcon(new GameIconLookup(craftworkItemIcon)).GetWrapOrEmpty().Handle, iconSizeVec, Vector2.Zero, Vector2.One);

                            ImGui.TableNextColumn();
                            ImGui.TextUnformatted(_botNames[(int)rec.CraftObjectId]);
                        }
                    }
                }
            }
        }
    }

    private void OverrideSideRecsLastWorkshopClipboard() {
        try {
            var overrideRecs = _parser.ParseRecOverrides(ImGui.GetClipboardText());
            if (overrideRecs.Count > Recommendations.Schedules.Count)
                throw new Exception($"Override list is longer than base schedule: {overrideRecs.Count} > {Recommendations.Schedules.Count}");
            OverrideSideRecsLastWorkshop(overrideRecs);
        }
        catch (Exception ex) {
            ReportError($"Error: {ex.Message}");
        }
    }

    private void OverrideSideRecsLastWorkshopSolver(bool nextWeek) {
        WithFavours(() => OverrideSideRecsLastWorkshop(_favourReader.SolveRecOverrides(nextWeek)));
    }

    private void OverrideSideRecsLastWorkshop(List<WorkshopSolver.WorkshopRec> overrides) {
        foreach ((var r, var o) in Recommendations.Schedules.Zip(overrides)) {
            if (r.Workshops.Count > 1)
                r.Workshops.RemoveAt(r.Workshops.Count - 1);
            r.Workshops.Add(o);
        }
        Recommendations = RecalculateUnlockedRecipes(Recommendations, _loadedNextWeek);
        if (overrides.Count > Recommendations.Schedules.Count)
            Service.ChatGui.Print("Warning: couldn't fit all overrides into base schedule", "visland");
    }

    private void OverrideSideRecsAsapClipboard() {
        try {
            var overrideRecs = _parser.ParseRecOverrides(ImGui.GetClipboardText());
            if (overrideRecs.Count > Recommendations.Schedules.Count * 4)
                throw new Exception($"Override list is longer than base schedule: {overrideRecs.Count} > 4 * {Recommendations.Schedules.Count}");
            OverrideSideRecsAsap(overrideRecs);
        }
        catch (Exception ex) {
            ReportError($"Error: {ex.Message}");
        }
    }

    private void OverrideSideRecsAsapSolver(bool nextWeek) {
        WithFavours(() => OverrideSideRecsAsap(_favourReader.SolveRecOverrides(nextWeek)));
    }

    private void OverrideSideRecsAsap(List<WorkshopSolver.WorkshopRec> overrides) {
        var nextOverride = 0;
        foreach (var r in Recommendations.Schedules) {
            var batchSize = Math.Min(4, overrides.Count - nextOverride);
            if (batchSize == 0)
                break;

            if (r.Workshops.Count > 1)
                r.Workshops.RemoveAt(r.Workshops.Count - 1);
            var maxLeft = 4 - batchSize;
            if (r.Workshops.Count > maxLeft)
                r.Workshops.RemoveRange(maxLeft, r.Workshops.Count - maxLeft);
            r.Workshops.AddRange(overrides.Skip(nextOverride).Take(batchSize));
            nextOverride += batchSize;
        }
        Recommendations = RecalculateUnlockedRecipes(Recommendations, _loadedNextWeek);
        if (nextOverride < overrides.Count)
            Service.ChatGui.Print("Warning: couldn't fit all overrides into base schedule", "visland");
    }

    private void ApplyRecommendations(bool nextWeek) {
        try {
            Recommendations = RecalculateUnlockedRecipes(Recommendations, nextWeek);
            _applier.ApplyRecommendations(Recommendations, nextWeek);
        }
        catch (Exception ex) {
            ReportError($"Error: {ex.Message}");
        }
    }

    private static WorkshopSolver.Recs RecalculateUnlockedRecipes(WorkshopSolver.Recs recommendations, bool nextWeek = false, bool notify = true)
        => WorkshopUtils.RecalculateRecipes(recommendations, nextWeek, notify);

    private static void ReportError(string msg, bool silent = false) {
        Service.Log.Error(msg);
        if (!silent)
            Service.ChatGui.PrintError(msg);
    }
}
