using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AeroLite.Core;

/// <summary>
/// The Wi-Fi radio switch of Windows, the one in quick settings. Bluetooth is not touched.
/// Changing it needs administrator rights.
/// </summary>
public static class WindowsWifi
{
    private const uint ClientVersion = 2;
    private const int RadioStateOpcode = 4;
    private const int RadioOn = 1;
    private const int RadioOff = 2;

    // WLAN_INTERFACE_INFO: a GUID, a 256-character description and a state.
    private const int InterfaceListHeader = 8;
    private const int InterfaceInfoSize = 16 + 512 + 4;

    /// <summary>
    /// Switches the Wi-Fi radio of every wireless adapter to the opposite of what it is now.
    /// Returns the new state, or null when the computer has no wireless adapter.
    /// </summary>
    public static bool? ToggleRadio()
    {
        Check(WlanOpenHandle(ClientVersion, IntPtr.Zero, out _, out IntPtr client));
        try
        {
            Check(WlanEnumInterfaces(client, IntPtr.Zero, out IntPtr list));
            try
            {
                int count = Marshal.ReadInt32(list);
                if (count == 0)
                    return null;

                var adapters = new Guid[count];
                for (int i = 0; i < count; i++)
                    adapters[i] = Marshal.PtrToStructure<Guid>(list + InterfaceListHeader + i * InterfaceInfoSize);

                bool turnOn = !adapters.Any(adapter => ReadPhys(client, adapter).Any(phy => phy.Software == RadioOn));
                foreach (Guid adapter in adapters)
                {
                    foreach (PhyRadioState phy in ReadPhys(client, adapter))
                        SetPhy(client, adapter, phy with { Software = turnOn ? RadioOn : RadioOff });
                }

                return turnOn;
            }
            finally
            {
                WlanFreeMemory(list);
            }
        }
        finally
        {
            _ = WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    private static PhyRadioState[] ReadPhys(IntPtr client, Guid adapter)
    {
        Check(WlanQueryInterface(client, ref adapter, RadioStateOpcode, IntPtr.Zero, out _, out IntPtr data, out _));
        try
        {
            // WLAN_RADIO_STATE: a count, then that many index/software/hardware triples.
            int count = Marshal.ReadInt32(data);
            var phys = new PhyRadioState[count];
            for (int i = 0; i < count; i++)
                phys[i] = Marshal.PtrToStructure<PhyRadioState>(data + sizeof(int) + i * Marshal.SizeOf<PhyRadioState>());
            return phys;
        }
        finally
        {
            WlanFreeMemory(data);
        }
    }

    private static void SetPhy(IntPtr client, Guid adapter, PhyRadioState state)
    {
        int size = Marshal.SizeOf<PhyRadioState>();
        IntPtr data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(state, data, fDeleteOld: false);
            Check(WlanSetInterface(client, ref adapter, RadioStateOpcode, (uint)size, data, IntPtr.Zero));
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    private static void Check(uint error)
    {
        if (error != 0)
            throw new Win32Exception((int)error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct PhyRadioState(int Index, int Software, int Hardware);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr client);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr client, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(
        IntPtr client, ref Guid adapter, int opcode, IntPtr reserved, out uint dataSize, out IntPtr data, out int valueType);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanSetInterface(
        IntPtr client, ref Guid adapter, int opcode, uint dataSize, IntPtr data, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
