// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace Kopru.Core.Bridge;

// Inspects children of the USB/IP virtual host controller (ROOT\USB\0000) via cfgmgr32.dll
// to catch Windows Code 43 (USB\VID_0000&PID_0000) or silently detached virtual pads.
public static class VirtualUsbHealth
{
    private const uint CR_SUCCESS = 0;
    private const uint CM_LOCATE_DEVNODE_NORMAL = 0x00000000;
    private const uint DN_HAS_PROBLEM = 0x00000400;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Child(out uint childDevInst, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Sibling(out uint siblingDevInst, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_IDW(uint devInst, char[] buffer, uint bufferLen, uint flags);

    public readonly record struct Report(bool RootFound, bool HasProblem, uint ProblemCode, string? ProblemDeviceId, int HealthySonyCount);

    public static Report Inspect()
    {
        if (CM_Locate_DevNodeW(out uint root, @"ROOT\USB\0000", CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS)
            return new Report(false, false, 0, null, 0);

        bool hasProblem = false;
        uint problemCode = 0;
        string? problemId = null;
        int healthySony = 0;

        ScanChildren(root, 0, ref hasProblem, ref problemCode, ref problemId, ref healthySony);
        return new Report(true, hasProblem, problemCode, problemId, healthySony);
    }

    private static void ScanChildren(uint parent, int depth, ref bool hasProblem, ref uint problemCode, ref string? problemId, ref int healthySony)
    {
        if (depth > 3) return;
        if (CM_Get_Child(out uint child, parent, 0) != CR_SUCCESS) return;

        uint current = child;
        while (true)
        {
            string id = GetDeviceId(current);
            if (CM_Get_DevNode_Status(out uint status, out uint prob, current, 0) == CR_SUCCESS)
            {
                bool isProb = (status & DN_HAS_PROBLEM) != 0 || prob != 0;
                bool isUnknownUsb = id.StartsWith(@"USB\VID_0000", StringComparison.OrdinalIgnoreCase);
                bool isSonyUsb = id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) &&
                                 id.Contains("VID_054C", StringComparison.OrdinalIgnoreCase);

                if (isUnknownUsb || (isSonyUsb && isProb))
                {
                    if (!hasProblem)
                    {
                        hasProblem = true;
                        problemCode = prob;
                        problemId = id;
                    }
                }
                else if (isSonyUsb && !isProb)
                {
                    healthySony++;
                }
            }

            ScanChildren(current, depth + 1, ref hasProblem, ref problemCode, ref problemId, ref healthySony);

            if (CM_Get_Sibling(out uint next, current, 0) != CR_SUCCESS)
                break;
            current = next;
        }
    }

    private static string GetDeviceId(uint devInst)
    {
        char[] buf = new char[260];
        if (CM_Get_Device_IDW(devInst, buf, (uint)buf.Length, 0) != CR_SUCCESS)
            return string.Empty;
        int nul = Array.IndexOf(buf, '\0');
        return nul >= 0 ? new string(buf, 0, nul) : new string(buf);
    }
}