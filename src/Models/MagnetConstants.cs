namespace Loupedeck.MagnetPlugin.Models
{
    using System;

    /// <summary>
    /// Shared domain constants for MagnetPlugin (app paths, preference keys, axis labels,
    /// special command identifiers, grid dimensions, and UI labels).
    /// </summary>
    internal static class MagnetConstants
    {
        public const String PluginDisplayName = "Magnet";
        public const String PluginGroupName = "";

        public const String MagnetAppPath = "/Applications/Magnet.app";
        public const String AppResourcesRelativePath = "Contents/Resources";
        public const String DefaultPlistFileName = "com.crowdcafe.windowmagnet.plist";
        public const String HorizontalCommandsFileName = "HorizontalCommands.json";
        public const String VerticalCommandsFileName = "VerticalCommands.json";

        public const String HorizontalCommandsKey = "horizontalCommands";
        public const String VerticalCommandsKey = "verticalCommands";

        public const String AxisHorizontal = "Horizontal";
        public const String AxisVertical = "Vertical";
        public const String GroupNamePrefix = "Group ";
        public const String PickerGroupSeparator = "###";

        public const Int32 LayoutSchemaVersion = 1;
        public const String LayoutFileName = "magnet-layout.json";
        public const String PluginDataFolderName = "MagnetPlugin";
        public const String GroupIdPrefix = "g_";
        public const Int32 MaxGroupNameLength = 60;
        public const String ReservedGroupNameHidden = "Hidden";
        public const String ReservedGroupNameUngrouped = "Ungrouped";
        public const String AppDataVendorFolderName = "Loupedeck";
        public const String LabelManageGroups = "Manage Groups";
        public const String OpenGroupManagerDisplayName = "Open Group Manager";
        public const String ManageGroupsDescription = "Opens the Magnet Group Manager web interface.";

        public const String SpecialNextDisplay = "nextDisplay";
        public const String SpecialPreviousDisplay = "previousDisplay";
        public const String SpecialCenter = "center";
        public const String SpecialRestore = "restore";
        public const String SpecialStayOnTop = "stayOnTop";

        public const Double HorizontalGridWidth = 24.0;
        public const Double HorizontalGridHeight = 12.0;
        public const Double VerticalGridWidth = 12.0;
        public const Double VerticalGridHeight = 24.0;

        // Vibrant Magnet blue (#0A84FF), shared by pill active regions and folder action backgrounds.
        public const Byte MagnetBlueR = 10;
        public const Byte MagnetBlueG = 132;
        public const Byte MagnetBlueB = 255;

        public const String LabelNoShortcuts = "No Shortcuts";
        public const String LabelBack = "Back";
        public const String LabelMissing = "Missing";
        public const String LabelRefresh = "Refresh";
        public const String LabelUnnamed = "Unnamed";
        public const String LabelCommand = "Command";
        public const String EmptySourceDescription = "none";

        public static IReadOnlyList<MagnetAxis> AllAxes { get; } =
        [
            MagnetAxis.Horizontal,
            MagnetAxis.Vertical,
        ];

        public static String GetAxisName(MagnetAxis axis) =>
            axis == MagnetAxis.Vertical ? AxisVertical : AxisHorizontal;

        public static Boolean TryParseAxisName(String? axisName, out MagnetAxis axis)
        {
            if (String.Equals(axisName, AxisHorizontal, StringComparison.Ordinal))
            {
                axis = MagnetAxis.Horizontal;
                return true;
            }

            if (String.Equals(axisName, AxisVertical, StringComparison.Ordinal))
            {
                axis = MagnetAxis.Vertical;
                return true;
            }

            axis = MagnetAxis.Horizontal;
            return false;
        }

        public static String FormatGroupName(Int32 oneBasedIndex) => $"{GroupNamePrefix}{oneBasedIndex}";

        public static String FormatPickerGroupName(MagnetAxis axis, String? groupName) =>
            String.IsNullOrWhiteSpace(groupName)
                ? GetAxisName(axis)
                : $"{GetAxisName(axis)}{PickerGroupSeparator}{groupName}";
    }
}
