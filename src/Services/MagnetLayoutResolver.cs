namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Pure functions for seeding an initial <see cref="MagnetLayout"/> from Magnet's divider sections,
    /// normalizing/validating user layouts, and resolving a <see cref="MagnetRawCatalog"/> +
    /// <see cref="MagnetLayout"/> into the live <see cref="MagnetCatalog"/>.
    /// </summary>
    internal static class MagnetLayoutResolver
    {
        public static MagnetLayout CreateSeedLayout(MagnetRawCatalog rawCatalog)
        {
            ArgumentNullException.ThrowIfNull(rawCatalog);

            return new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                BuildSeedAxisLayout(rawCatalog.SeedGroups, MagnetAxis.Horizontal),
                BuildSeedAxisLayout(rawCatalog.SeedGroups, MagnetAxis.Vertical));
        }

        private static MagnetAxisLayout BuildSeedAxisLayout(IReadOnlyList<MagnetRawGroup> seedGroups, MagnetAxis axis)
        {
            var axisTag = axis == MagnetAxis.Vertical ? "v" : "h";
            var groups = new List<MagnetGroupDefinition>();
            var index = 0;

            foreach (var seedGroup in seedGroups)
            {
                if (seedGroup.Axis != axis)
                {
                    continue;
                }

                index++;
                groups.Add(new MagnetGroupDefinition(
                    $"{MagnetConstants.GroupIdPrefix}{axisTag}_{index}",
                    seedGroup.SeedName,
                    seedGroup.Commands.Select(c => c.Id).ToArray()));
            }

            return new MagnetAxisLayout(groups, [], []);
        }

        /// <summary>
        /// Validates structural invariants of <paramref name="layout"/> (version, non-null collections,
        /// unique group IDs, valid unique group names, and no duplicate command IDs).
        /// Returns a normalized copy with trimmed group names when valid.
        /// </summary>
        public static Boolean TryValidateStructure(
            MagnetLayout? layout,
            out MagnetLayout? normalizedLayout,
            out String? errorMessage)
        {
            normalizedLayout = null;

            if (layout is null)
            {
                errorMessage = "Layout cannot be null.";
                return false;
            }

            if (layout.Version != MagnetConstants.LayoutSchemaVersion)
            {
                errorMessage = $"Unsupported layout version {layout.Version}; expected {MagnetConstants.LayoutSchemaVersion}.";
                return false;
            }

            var seenGroupIds = new HashSet<String>(StringComparer.Ordinal);
            var seenCommandIds = new HashSet<String>(StringComparer.Ordinal);

            if (!TryValidateAxisLayout(layout.Horizontal, MagnetAxis.Horizontal, seenGroupIds, seenCommandIds, out var normalizedHorizontal, out errorMessage)
                || !TryValidateAxisLayout(layout.Vertical, MagnetAxis.Vertical, seenGroupIds, seenCommandIds, out var normalizedVertical, out errorMessage))
            {
                return false;
            }

            normalizedLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                normalizedHorizontal!,
                normalizedVertical!);
            errorMessage = null;
            return true;
        }

        /// <summary>
        /// Validates both structure and live-catalog membership (rejects unknown command IDs
        /// or commands placed under the wrong axis).
        /// </summary>
        public static Boolean TryValidateForCatalog(
            MagnetLayout? layout,
            MagnetRawCatalog rawCatalog,
            out MagnetLayout? normalizedLayout,
            out String? errorMessage)
        {
            ArgumentNullException.ThrowIfNull(rawCatalog);

            if (!TryValidateStructure(layout, out normalizedLayout, out errorMessage))
            {
                return false;
            }

            if (!TryValidateAxisCommandsAgainstCatalog(normalizedLayout!.Horizontal, MagnetAxis.Horizontal, rawCatalog, out errorMessage)
                || !TryValidateAxisCommandsAgainstCatalog(normalizedLayout.Vertical, MagnetAxis.Vertical, rawCatalog, out errorMessage))
            {
                normalizedLayout = null;
                return false;
            }

            return true;
        }

        public static MagnetCatalog Resolve(MagnetRawCatalog rawCatalog, MagnetLayout layout)
        {
            ArgumentNullException.ThrowIfNull(rawCatalog);
            ArgumentNullException.ThrowIfNull(layout);

            var visibleCommands = new List<MagnetCommand>(rawCatalog.Commands.Count);
            var resolvedGroups = new List<MagnetGroup>();
            var ungroupedCommands = new List<MagnetCommand>();

            ResolveAxis(
                rawCatalog,
                layout.Horizontal,
                MagnetAxis.Horizontal,
                visibleCommands,
                resolvedGroups,
                ungroupedCommands);

            ResolveAxis(
                rawCatalog,
                layout.Vertical,
                MagnetAxis.Vertical,
                visibleCommands,
                resolvedGroups,
                ungroupedCommands);

            return new MagnetCatalog(
                visibleCommands,
                resolvedGroups,
                ungroupedCommands,
                rawCatalog.SourceDescription,
                rawCatalog.SkippedWithoutShortcutCount,
                rawCatalog.SkippedInvalidCount);
        }

        private static void ResolveAxis(
            MagnetRawCatalog rawCatalog,
            MagnetAxisLayout axisLayout,
            MagnetAxis axis,
            List<MagnetCommand> visibleCommands,
            List<MagnetGroup> resolvedGroups,
            List<MagnetCommand> ungroupedCommands)
        {
            var assignedIds = new HashSet<String>(StringComparer.Ordinal);

            // Claim hidden IDs first so they never appear in groups or ungrouped.
            // Commands that changed axis in Magnet no longer match rawCmd.Axis == axis,
            // so they fall through to Ungrouped on their new axis.
            if (axisLayout.Hidden is not null)
            {
                foreach (var hiddenId in axisLayout.Hidden)
                {
                    if (rawCatalog.ById.TryGetValue(hiddenId, out var rawCmd) && rawCmd.Axis == axis)
                    {
                        assignedIds.Add(hiddenId);
                    }
                }
            }

            if (axisLayout.Groups is not null)
            {
                foreach (var groupDef in axisLayout.Groups)
                {
                    if (groupDef.CommandIds is null || groupDef.CommandIds.Count == 0)
                    {
                        continue;
                    }

                    var groupCommands = new List<MagnetCommand>(groupDef.CommandIds.Count);
                    foreach (var cmdId in groupDef.CommandIds)
                    {
                        if (rawCatalog.ById.TryGetValue(cmdId, out var rawCmd)
                            && rawCmd.Axis == axis
                            && assignedIds.Add(cmdId))
                        {
                            var grouped = rawCmd with { GroupName = groupDef.Name };
                            groupCommands.Add(grouped);
                            visibleCommands.Add(grouped);
                        }
                    }

                    if (groupCommands.Count > 0)
                    {
                        resolvedGroups.Add(new MagnetGroup(groupDef.Id, axis, groupDef.Name, groupCommands));
                    }
                }
            }

            // Ordered ungrouped commands first, then any newly discovered commands in Magnet order.
            if (axisLayout.UngroupedOrder is not null)
            {
                foreach (var cmdId in axisLayout.UngroupedOrder)
                {
                    if (rawCatalog.ById.TryGetValue(cmdId, out var rawCmd)
                        && rawCmd.Axis == axis
                        && assignedIds.Add(cmdId))
                    {
                        var ungrouped = rawCmd with { GroupName = null };
                        ungroupedCommands.Add(ungrouped);
                        visibleCommands.Add(ungrouped);
                    }
                }
            }

            foreach (var rawCmd in rawCatalog.Commands)
            {
                if (rawCmd.Axis == axis && assignedIds.Add(rawCmd.Id))
                {
                    var ungrouped = rawCmd with { GroupName = null };
                    ungroupedCommands.Add(ungrouped);
                    visibleCommands.Add(ungrouped);
                }
            }
        }

        private static Boolean TryValidateAxisLayout(
            MagnetAxisLayout? axisLayout,
            MagnetAxis axis,
            HashSet<String> seenGroupIds,
            HashSet<String> seenCommandIds,
            out MagnetAxisLayout? normalized,
            out String? errorMessage)
        {
            normalized = null;
            var axisLabel = MagnetConstants.GetAxisName(axis);

            if (axisLayout is null)
            {
                errorMessage = $"{axisLabel} layout section is missing.";
                return false;
            }

            if (axisLayout.Groups is null || axisLayout.UngroupedOrder is null || axisLayout.Hidden is null)
            {
                errorMessage = $"{axisLabel} layout section contains null lists.";
                return false;
            }

            var seenGroupNames = new HashSet<String>(StringComparer.OrdinalIgnoreCase);
            var normalizedGroups = new List<MagnetGroupDefinition>(axisLayout.Groups.Count);

            foreach (var group in axisLayout.Groups)
            {
                if (group is null)
                {
                    errorMessage = $"{axisLabel} contains a null group entry.";
                    return false;
                }

                var groupId = group.Id?.Trim() ?? String.Empty;
                if (String.IsNullOrEmpty(groupId))
                {
                    errorMessage = $"{axisLabel} contains a group with an empty ID.";
                    return false;
                }

                if (ContainsForbiddenCharacter(groupId))
                {
                    errorMessage = "Group IDs cannot contain < or > or control characters.";
                    return false;
                }

                if (!seenGroupIds.Add(groupId))
                {
                    errorMessage = $"Duplicate group ID '{groupId}'.";
                    return false;
                }

                var trimmedName = group.Name?.Trim() ?? String.Empty;
                if (String.IsNullOrEmpty(trimmedName))
                {
                    errorMessage = $"Group name in {axisLabel} cannot be empty.";
                    return false;
                }

                if (ContainsForbiddenCharacter(trimmedName))
                {
                    errorMessage = "Group names cannot contain < or > or control characters.";
                    return false;
                }

                if (trimmedName.Length > MagnetConstants.MaxGroupNameLength)
                {
                    errorMessage = $"Group name '{trimmedName}' exceeds {MagnetConstants.MaxGroupNameLength} characters.";
                    return false;
                }

                if (String.Equals(trimmedName, MagnetConstants.ReservedGroupNameHidden, StringComparison.OrdinalIgnoreCase)
                    || String.Equals(trimmedName, MagnetConstants.ReservedGroupNameUngrouped, StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = $"Group name '{trimmedName}' is reserved.";
                    return false;
                }

                if (!seenGroupNames.Add(trimmedName))
                {
                    errorMessage = $"Duplicate group name '{trimmedName}' in {axisLabel}.";
                    return false;
                }

                if (group.CommandIds is null)
                {
                    errorMessage = $"Group '{trimmedName}' has null commandIds.";
                    return false;
                }

                if (!TryValidateCommandIdList(group.CommandIds, $"group '{trimmedName}'", seenCommandIds, out var cleanCmdIds, out errorMessage))
                {
                    return false;
                }

                normalizedGroups.Add(new MagnetGroupDefinition(groupId, trimmedName, cleanCmdIds!));
            }

            if (!TryValidateCommandIdList(axisLayout.UngroupedOrder, $"{axisLabel} ungroupedOrder", seenCommandIds, out var cleanUngrouped, out errorMessage)
                || !TryValidateCommandIdList(axisLayout.Hidden, $"{axisLabel} hidden", seenCommandIds, out var cleanHidden, out errorMessage))
            {
                return false;
            }

            normalized = new MagnetAxisLayout(normalizedGroups, cleanUngrouped!, cleanHidden!);
            errorMessage = null;
            return true;
        }

        private static Boolean TryValidateCommandIdList(
            IReadOnlyList<String> commandIds,
            String context,
            HashSet<String> seenCommandIds,
            out IReadOnlyList<String>? cleaned,
            out String? errorMessage)
        {
            var list = new List<String>(commandIds.Count);
            foreach (var rawId in commandIds)
            {
                if (String.IsNullOrWhiteSpace(rawId))
                {
                    cleaned = null;
                    errorMessage = $"Empty command ID in {context}.";
                    return false;
                }

                if (ContainsForbiddenCharacter(rawId))
                {
                    cleaned = null;
                    errorMessage = $"Command ID in {context} contains invalid characters.";
                    return false;
                }

                if (!seenCommandIds.Add(rawId))
                {
                    cleaned = null;
                    errorMessage = $"Duplicate command ID '{rawId}' in layout (found again in {context}).";
                    return false;
                }

                list.Add(rawId);
            }

            cleaned = list;
            errorMessage = null;
            return true;
        }

        private static Boolean TryValidateAxisCommandsAgainstCatalog(
            MagnetAxisLayout axisLayout,
            MagnetAxis axis,
            MagnetRawCatalog rawCatalog,
            out String? errorMessage)
        {
            var axisLabel = MagnetConstants.GetAxisName(axis);

            foreach (var group in axisLayout.Groups)
            {
                if (!CheckIdsInAxis(group.CommandIds, axis, axisLabel, rawCatalog, out errorMessage))
                {
                    return false;
                }
            }

            if (!CheckIdsInAxis(axisLayout.UngroupedOrder, axis, axisLabel, rawCatalog, out errorMessage)
                || !CheckIdsInAxis(axisLayout.Hidden, axis, axisLabel, rawCatalog, out errorMessage))
            {
                return false;
            }

            errorMessage = null;
            return true;
        }

        private static Boolean CheckIdsInAxis(
            IReadOnlyList<String> commandIds,
            MagnetAxis axis,
            String axisLabel,
            MagnetRawCatalog rawCatalog,
            out String? errorMessage)
        {
            foreach (var id in commandIds)
            {
                if (!rawCatalog.ById.TryGetValue(id, out var cmd))
                {
                    errorMessage = $"Unknown command ID '{id}'.";
                    return false;
                }

                if (cmd.Axis != axis)
                {
                    errorMessage = $"Command '{id}' belongs to {MagnetConstants.GetAxisName(cmd.Axis)}, not {axisLabel}.";
                    return false;
                }
            }

            errorMessage = null;
            return true;
        }

        private static Boolean ContainsForbiddenCharacter(String value) =>
            value.Any(c => c == '<' || c == '>' || Char.IsControl(c));
    }
}
