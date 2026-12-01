// ETS2BeamProbe - diagnostic-only plugin.
// Does NOT touch the screen and does NOT write game memory.
// On F10 it dumps, for every beam-group run, the structures its pointers reference,
// plus a snapshot of the SCSTelemetry shared memory. Used to develop data-driven
// identification of the player's vehicle.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>
#include <vector>

static const int   kRangeOff = 0x60;
static const int   kGroupOff = 0x20;
static const int   kGroupStride = 0xB8;
static const int   kMaxRun = 8;
static const int   kMaxDumpBytes = 256;     // bytes dumped per pointer target
static const int   kMaxPointers = 6;
static const int   kMaxGroups = 600;

static volatile LONG g_run = 1;
static HMODULE g_self = NULL;
static char g_dir[MAX_PATH];
static int  g_dumpIndex = 0;
static int  g_enabled = 1;

// ---------------------------------------------------------------- helpers

static void LogLine(const char* fmt, ...)
{
    char path[MAX_PATH];
    sprintf_s(path, "%s\\BeamProbe.log", g_dir);
    FILE* f = fopen(path, "a");
    if (!f) return;
    SYSTEMTIME st; GetLocalTime(&st);
    fprintf(f, "%02d:%02d:%02d ", st.wHour, st.wMinute, st.wSecond);
    va_list ap; va_start(ap, fmt);
    vfprintf(f, fmt, ap);
    va_end(ap);
    fprintf(f, "\n");
    fclose(f);
}

static bool ReadRaw(unsigned long long addr, void* out, size_t n)
{
    __try { memcpy(out, (const void*)addr, n); return true; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

static void ScanGroups(std::vector<unsigned long long>& out)
{
    out.clear();
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE &&
                  mbi.Protect != PAGE_NOACCESS && (mbi.Protect & PAGE_GUARD) == 0 &&
                  size <= (8ull << 20) && size > 0x80;
        if (ok)
        {
            __try
            {
                const BYTE* p = (const BYTE*)base;
                for (unsigned long long off = kRangeOff; off + 12 <= size; off += 4)
                {
                    float angle = *(const float*)(p + off + 4);
                    float aspect = *(const float*)(p + off + 8);
                    float range = *(const float*)(p + off);
                    float absAspect = aspect < 0 ? -aspect : aspect;
                    bool strict = (angle == 65.0f && aspect == 2.0f && range >= 40.0f && range <= 400.0f);
                    bool relaxed = (angle >= 20.0f && angle <= 170.0f) &&
                                   (absAspect >= 0.2f && absAspect <= 9.0f) &&
                                   (range >= 25.0f && range <= 600.0f);
                    if (!strict && !relaxed) continue;
                    unsigned long long gb = base + off - kRangeOff;
                    // same validation as the release plugin: sane rotations + a
                    // plausible neighbouring group for relaxed matches
                    float rl[3], rr[3];
                    if (!ReadRaw(gb + kGroupOff, rl, sizeof(rl))) continue;
                    if (!ReadRaw(gb + kGroupOff + 12, rr, sizeof(rr))) continue;
                    bool rotOk = fabsf(rl[0]) < 90 && fabsf(rl[1]) < 90 && fabsf(rl[2]) < 90 &&
                                 fabsf(rr[0]) < 90 && fabsf(rr[1]) < 90 && fabsf(rr[2]) < 90;
                    if (!rotOk) continue;
                    if (!strict)
                    {
                        float n1[3], n2[3];
                        if (!ReadRaw(gb + kGroupStride + kRangeOff, n1, sizeof(n1))) continue;
                        if (!ReadRaw(gb + kGroupStride + kGroupOff, n2, sizeof(n2))) continue;
                        bool nOk = n1[0] >= 25.0f && n1[0] <= 600.0f &&
                                   n1[1] >= 20.0f && n1[1] <= 170.0f &&
                                   fabsf(n2[0]) < 90 && fabsf(n2[1]) < 90;
                        if (!nOk) continue;
                    }
                    out.push_back(gb);
                    if ((int)out.size() >= kMaxGroups) break;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
        if ((int)out.size() >= kMaxGroups) break;
    }
}

// ---------------------------------------------------------------- dump

static void DumpAll()
{
    g_dumpIndex++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\probe-dump-%02d.txt", g_dir, g_dumpIndex);
    FILE* f = fopen(path, "w");
    if (!f) { LogLine("cannot open %s", path); return; }

    std::vector<unsigned long long> groups;
    ScanGroups(groups);

    // runs of contiguous groups
    struct Run { unsigned long long g[kMaxRun]; int n; };
    std::vector<Run> runs;
    for (size_t i = 0; i < groups.size(); )
    {
        Run r; ZeroMemory(&r, sizeof(r));
        size_t j = i;
        while (j < groups.size() && r.n < kMaxRun)
        {
            if (r.n > 0 && groups[j] - groups[j - 1] != (unsigned long long)kGroupStride) break;
            r.g[r.n++] = groups[j];
            j++;
        }
        runs.push_back(r);
        i = j;
    }

    fprintf(f, "# probe dump %d\n", g_dumpIndex);
    fprintf(f, "groups %d runs %d\n", (int)groups.size(), (int)runs.size());

    for (size_t ri = 0; ri < runs.size(); ri++)
    {
        const Run& r = runs[ri];
        fprintf(f, "RUN %d n=%d base=0x%llX\n", (int)ri, r.n, r.g[0]);
        for (int gi = 0; gi < r.n; gi++)
        {
            float t[3], rl[3], rr[3];
            if (!ReadRaw(r.g[gi] + kRangeOff, t, sizeof(t))) continue;
            if (!ReadRaw(r.g[gi] + kGroupOff, rl, sizeof(rl))) continue;
            if (!ReadRaw(r.g[gi] + kGroupOff + 12, rr, sizeof(rr))) continue;
            fprintf(f, " G%d base=0x%llX range=%.3f angle=%.3f aspect=%.3f rotL=%.3f,%.3f,%.3f rotR=%.3f,%.3f,%.3f\n",
                gi, r.g[gi], t[0], t[1], t[2], rl[0], rl[1], rl[2], rr[0], rr[1], rr[2]);
        }

        // the six qwords that live inside the first group record
        unsigned long long q[kMaxPointers] = { 0 };
        ReadRaw(r.g[0] + 0x60, q, sizeof(q));
        fprintf(f, " Q");
        for (int k = 0; k < kMaxPointers; k++) fprintf(f, " 0x%llX", q[k]);
        fprintf(f, "\n");

        for (int k = 0; k < kMaxPointers; k++)
        {
            unsigned long long p = q[k];
            if (p < 0x10000ULL || p > 0x7FFFFFFFFFFFULL || (p & 7)) continue;
            BYTE buf[kMaxDumpBytes];
            if (!ReadRaw(p, buf, sizeof(buf))) continue;
            fprintf(f, " P%d 0x%llX:", k, p);
            for (int b = 0; b < kMaxDumpBytes; b++) fprintf(f, " %02X", buf[b]);
            fprintf(f, "\n");
        }
    }

    // telemetry snapshot (helps locating the player's world placement later)
    HANDLE h = OpenFileMappingW(FILE_MAP_READ, FALSE, L"SCSTelemetry");
    if (h)
    {
        const BYTE* shm = (const BYTE*)MapViewOfFile(h, FILE_MAP_READ, 0, 0, 16384);
        if (shm)
        {
            fprintf(f, "SHM 16384\n");
            for (int i = 0; i < 16384; i += 16)
            {
                fprintf(f, " S%04X:", i);
                for (int b = 0; b < 16; b++) fprintf(f, " %02X", shm[i + b]);
                fprintf(f, "\n");
            }
            UnmapViewOfFile(shm);
        }
        CloseHandle(h);
    }
    fclose(f);
    LogLine("dump #%d written: %s (groups=%d runs=%d)", g_dumpIndex, path, (int)groups.size(), (int)runs.size());
}

// ---------------------------------------------------------------- worker

static DWORD WINAPI Worker(LPVOID)
{
    LogLine("probe thread started (pid=%lu)", GetCurrentProcessId());
    bool prev = false;
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        bool down = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
        if (down && !prev && g_enabled) { LogLine("F10 -> dumping"); DumpAll(); }
        prev = down;
        Sleep(50);
    }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE mod, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_self = mod;
        DisableThreadLibraryCalls(mod);
        GetModuleFileNameA(mod, g_dir, MAX_PATH);
        char* s = strrchr(g_dir, '\\');
        if (s) *s = 0;
        LogLine("---- probe loaded ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe unloaded ----");
    }
    return TRUE;
}

extern "C" __declspec(dllexport) void scs_telemetry_init(unsigned int version, const void* params)
{
    LogLine("scs_telemetry_init(version=%u)", version);
    static HANDLE th = NULL;
    if (!th) th = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
}

extern "C" __declspec(dllexport) void scs_telemetry_shutdown(void)
{
    LogLine("scs_telemetry_shutdown");
    InterlockedExchange(&g_run, 0);
}