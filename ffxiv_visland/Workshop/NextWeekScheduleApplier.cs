using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System;
using System.Collections.Generic;
using System.Linq;
using visland.Helpers;
using static visland.Workshop.WorkshopSolver;

namespace visland.Workshop;

internal static unsafe class NextWeekScheduleApplier {
    private record struct Entry(int Cycle, int Workshop, SlotRec Slot);
    private const int ScheduleRequestPending = 1;
    private const int ScheduleResponseReceived = 2;

    public static IEnumerable<bool> Apply(Recs schedule, Func<uint, int> duration, Action<int> checkingCycle) {
        var (agent, initialCycle) = GetAgent();
        var week = WorkshopUtils.CurrentWeek().index;
        var toAdd = new List<Entry>();
        try {
            foreach (var step in WaitForSchedule(agent))
                yield return false;
            var restDays = ReadRestDays(agent);
            // Read all seven next-week cycles before making any changes. Existing matching entries
            // can be reused, but extra entries can affect both capacity and efficiency accounting.
            var byCycle = schedule.Enumerate().ToDictionary(d => d.cycle, d => d.rec);
            if ((restDays & schedule.CyclesMask) != 0)
                throw new InvalidOperationException(Localization.FormatText(LocalizationKeys.NextWeek.RestConflict,
                    ScheduleApplier.FormatCycleMask(restDays & schedule.CyclesMask)));

            for (var cycle = 1; cycle <= 7; ++cycle) {
                if ((restDays & (1u << (cycle - 1))) != 0)
                    continue;

                checkingCycle(cycle);
                var gameCycle = cycle + 6;
                foreach (var step in WaitForCycle(agent, gameCycle))
                    yield return false;

                var plannedDay = byCycle.GetValueOrDefault(cycle);
                for (var workshop = 0; workshop < 4; ++workshop) {
                    var target = plannedDay?.Workshops[workshop].Slots ?? [];
                    var pending = GetMissingSlots(agent, workshop, target, duration);
                    if (pending == null)
                        throw new InvalidOperationException(Localization.FormatText(LocalizationKeys.NextWeek.EntryConflict, cycle, workshop + 1));
                    toAdd.AddRange(pending.Select(slot => new Entry(gameCycle, workshop, slot)));
                }
                yield return false;
            }

            if (WorkshopUtils.CurrentWeek().index != week || ReadRestDays(agent) != restDays)
                throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.WeekOrRestChanged));

            foreach (var entry in toAdd)
                if (!WorkshopUtils.ScheduleItemToWorkshop(entry.Slot.CraftObjectId, entry.Slot.Slot, entry.Cycle, entry.Workshop))
                    throw new InvalidOperationException(Localization.FormatText(LocalizationKeys.NextWeek.UnavailableCraft, entry.Slot.CraftObjectId));
        }
        finally {
            RestoreCycle(agent, initialCycle);
        }

        Service.ChatGui.Print(toAdd.Count == 0
            ? Localization.GetText(LocalizationKeys.NextWeek.AlreadyApplied)
            : Localization.FormatText(LocalizationKeys.NextWeek.SubmittedCount, toAdd.Count), Plugin.Name);
    }

    private static IEnumerable<bool> WaitForSchedule(nint agent) {
        var deadline = Environment.TickCount64 + 2_500;
        while (true) {
            var state = ReadCycleState(agent);
            if (HasScheduleData(state.UpdateState, state.Flags1, state.Flags2))
                yield break;
            if (Environment.TickCount64 >= deadline) {
                Service.Log.Warning($"Workshop agenda not ready (displayed={state.Cycle}, update={state.UpdateState}, flags1=0x{(byte)state.Flags1:X2}, flags2=0x{(byte)state.Flags2:X2})");
                throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.AgendaTimeout));
            }
            yield return false;
        }
    }

    private static IEnumerable<bool> WaitForCycle(nint agent, int cycle) {
        var deadline = Environment.TickCount64 + 2_500;
        if (SelectCycle(agent, cycle))
            yield return false;

        while (true) {
            var state = ReadCycleState(agent);
            // Selection can update on the next UI tick. Do not read the previous cycle's slots.
            if (state.Cycle == cycle && IsCycleReadable(state.UpdateState, state.Flags1, state.Flags2))
                yield break;

            if (Environment.TickCount64 >= deadline) {
                Service.Log.Warning($"Workshop cycle {cycle} did not become readable (displayed={state.Cycle}, update={state.UpdateState}, flags1=0x{(byte)state.Flags1:X2}, flags2=0x{(byte)state.Flags2:X2})");
                throw new InvalidOperationException(Localization.FormatText(LocalizationKeys.NextWeek.CycleUnavailable,
                    cycle >= 7 ? Localization.GetText(LocalizationKeys.NextWeek.FollowingWeek) : Localization.GetText(LocalizationKeys.NextWeek.ThisWeek), cycle % 7 + 1));
            }
            yield return false;
        }
    }

    internal static List<SlotRec>? MissingSlots(List<SlotRec> target, IEnumerable<(SlotRec Slot, int Duration)> actual, Func<uint, int> duration) {
        var missing = new List<SlotRec>(target);
        foreach (var (slot, hours) in actual) {
            var index = missing.FindIndex(s => s.Slot == slot.Slot && s.CraftObjectId == slot.CraftObjectId);
            if (index < 0 || duration(slot.CraftObjectId) != hours)
                return null;
            missing.RemoveAt(index);
        }
        return missing;
    }

    private static (nint Agent, int Cycle) GetAgent() {
        var agent = AgentMJICraftSchedule.Instance();
        if (agent == null || agent->Data == null || WorkshopUtils.GetMaxWorkshops() != 4)
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.OpenAgenda));
        return ((nint)agent, agent->Data->CycleDisplayed);
    }

    private static bool SelectCycle(nint agent, int cycle) {
        if (ValidateAgent(agent)->CycleDisplayed == cycle)
            return false;
        ((AgentMJICraftSchedule*)agent)->SetDisplayedCycle(cycle);
        return true;
    }

    private static void RestoreCycle(nint address, int cycle) {
        var agent = AgentMJICraftSchedule.Instance();
        if (agent != null && (nint)agent == address && agent->Data != null) {
            agent->SetDisplayedCycle(cycle);
            agent->Data->Flags1 |= AgentMJICraftSchedule.DataFlags1.MaterialsUpdated;
        }
    }

    private static List<SlotRec>? GetMissingSlots(nint agent, int workshop, List<SlotRec> target, Func<uint, int> duration) {
        var actual = ValidateAgent(agent)->WorkshopSchedules[workshop];
        if (actual.NumScheduleEntries > actual.EntryData.Length)
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.InvalidSchedule));
        return MissingSlots(target, actual.EntryData[..actual.NumScheduleEntries].ToArray()
            .Select(e => (new SlotRec(e.StartingSlot, e.CraftObjectId), (int)e.Duration)), duration);
    }

    private static uint ReadRestDays(nint agent) => (ValidateAgent(agent)->RestCycles >> 7) & 0x7F;

    private static (int Cycle, int UpdateState, AgentMJICraftSchedule.DataFlags1 Flags1, AgentMJICraftSchedule.DataFlags2 Flags2) ReadCycleState(nint agent) {
        var data = ValidateAgent(agent);
        return (data->CycleDisplayed, data->UpdateState, data->Flags1, data->Flags2);
    }

    internal static bool IsCycleReadable(int updateState, AgentMJICraftSchedule.DataFlags1 flags1, AgentMJICraftSchedule.DataFlags2 flags2) {
        // The workshop can display cached schedules without a new response or the availability bit.
        return (flags2 & AgentMJICraftSchedule.DataFlags2.DisableInteraction) == 0 && HasScheduleData(updateState, flags1, flags2);
    }

    private static bool HasScheduleData(int updateState, AgentMJICraftSchedule.DataFlags1 flags1, AgentMJICraftSchedule.DataFlags2 flags2) {
        return updateState != ScheduleRequestPending
            && (updateState == ScheduleResponseReceived
                || (flags1 & AgentMJICraftSchedule.DataFlags1.DataInitialized) != 0
                || (flags2 & AgentMJICraftSchedule.DataFlags2.ScheduleDataAvailable) != 0);
    }

    private static AgentMJICraftSchedule.ScheduleData* ValidateAgent(nint address) {
        var agent = AgentMJICraftSchedule.Instance();
        if (agent == null || (nint)agent != address || agent->Data == null)
            throw new InvalidOperationException(Localization.GetText(LocalizationKeys.NextWeek.AgendaClosed));
        return agent->Data;
    }
}
