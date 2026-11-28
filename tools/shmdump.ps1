param([Parameter(Mandatory=$true)][string]$Out, [int]$Bytes = 4096)
$ErrorActionPreference='Continue'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Shm3 {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);
  [DllImport("kernel32.dll", SetLastError=true)] public static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint offHigh, uint offLow, UIntPtr bytes);
  [DllImport("kernel32.dll")] public static extern bool UnmapViewOfFile(IntPtr p);
  [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
  public static string Dump(string name, int bytes, string path, out int errOpen, out int errMap) {
    errOpen = 0; errMap = 0;
    IntPtr h = OpenFileMappingW(0x0004, false, name);
    if (h == IntPtr.Zero) { errOpen = Marshal.GetLastWin32Error(); return "open failed"; }
    IntPtr p = MapViewOfFile(h, 0x0004, 0, 0, new UIntPtr((ulong)bytes));
    if (p == IntPtr.Zero) { errMap = Marshal.GetLastWin32Error(); CloseHandle(h); return "map failed"; }
    byte[] buf = new byte[bytes];
    Marshal.Copy(p, buf, 0, bytes);
    UnmapViewOfFile(p);
    CloseHandle(h);
    System.IO.File.WriteAllBytes(path, buf);
    return "ok";
  }
}
"@
foreach($size in @($Bytes, 16384, 65536)){
  $e1=0; $e2=0
  $r = [Shm3]::Dump("SCSTelemetry", $size, $Out, [ref]$e1, [ref]$e2)
  Write-Output ("size={0} -> {1} (openErr={2} mapErr={3})" -f $size, $r, $e1, $e2)
  if($r -eq "ok"){ break }
}