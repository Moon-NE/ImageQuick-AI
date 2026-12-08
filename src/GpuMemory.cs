using System.Runtime.InteropServices;
namespace ImageQuick;
// English PDH names work on localized Windows versions. Dedicated bytes belong to this PID.
internal static class GpuMemory
{
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhOpenQuery(string? data,IntPtr user,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhAddEnglishCounter(IntPtr q,string path,IntPtr user,out IntPtr counter);
    [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll",EntryPoint="PdhGetFormattedCounterArrayW")]static extern uint ArrayValues(IntPtr counter,uint format,ref uint size,out uint count,IntPtr data);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Sequential)]struct Item{public IntPtr Name;public uint Status;public long Value;}
    internal static long Dedicated(){
        if(PdhOpenQuery(null,IntPtr.Zero,out var q)!=0)return -1;try{
            if(PdhAddEnglishCounter(q,@"\GPU Process Memory(*)\Dedicated Usage",IntPtr.Zero,out var c)!=0||PdhCollectQueryData(q)!=0)return -1;
            uint size=0;ArrayValues(c,0x400,ref size,out _,IntPtr.Zero);if(size==0)return -1;
            IntPtr data=Marshal.AllocHGlobal(checked((int)size));try{
                if(ArrayValues(c,0x400,ref size,out uint count,data)!=0)return -1;long total=0;string needle="pid_"+Environment.ProcessId+"_";
                for(int i=0;i<count;i++){var it=Marshal.PtrToStructure<Item>(data+i*Marshal.SizeOf<Item>());
                    if(it.Status<=1 && Marshal.PtrToStringUni(it.Name)?.StartsWith(needle,StringComparison.OrdinalIgnoreCase)==true)total+=it.Value;}
                return total;
            }finally{Marshal.FreeHGlobal(data);}
        }finally{PdhCloseQuery(q);}
    }
}

