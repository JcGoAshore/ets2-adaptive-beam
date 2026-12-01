// ETS2BeamProbe5 - class-pointer hypothesis test.
// Idea: a head-light record may start with a vtable/class pointer at +0x00 while the
// range/angle/aspect triple sits at +0x60. If so, enumerating every object whose first
// qword equals that class pointer gives all head-light records without any screen work.
// Read-only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>
#include <vector>

static volatile LONG g_run = 1;
static char g_dir[MAX_PATH];
static int  g_dumpIndex = 0;
static FILE* g_log = NULL;

static void LogLine(const char* fmt, ...)
{
    if (!g_log) return;
    SYSTEMTIME st; GetLocalTime(&st);
    fprintf(g_log, "%02d:%02d:%02d ", st.wHour, st.wMinute, st.wSecond);
    va_list ap; va_start(ap, fmt);
    vfprintf(g_log, fmt, ap);
    va_end(ap);
    fprintf(g_log, "\n");
    fflush(g_log);
}

static bool ReadRaw(unsigned long long a, void* out, size_t n)
{
    __try { memcpy(out, (const void*)a, n); return true; }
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
                  (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 &&
                  size <= (8ull << 20) && size > 0x80;
        if (ok)
        {
            __try
            {
                const BYTE* p = (const BYTE*)base;
                for (unsigned long long off = 0x60; off + 12 <= size; off += 4)
                {
                    float angle = *(const float*)(p + off + 4);
                    float aspect = *(const float*)(p + off + 8);
                    float range = *(const float*)(p + off);
                    float aa = aspect < 0 ? -aspect : aspect;
                    bool strict = (angle == 65.0f && aspect == 2.0f && range >= 40.0f && range <= 400.0f);
                    bool relaxed = (angle >= 20.0f && angle <= 170.0f) && (aa >= 0.2f && aa <= 9.0f) &&
                                   (range >= 25.0f && range <= 600.0f);
                    if (!strict && !relaxed) continue;
                    unsigned long long gb = base + off - 0x60;
                    float rl[3], rr[3];
                    if (!ReadRaw(gb + 0x20, rl, sizeof(rl))) continue;
                    if (!ReadRaw(gb + 0x2C, rr, sizeof(rr))) continue;
                    if (fabsf(rl[0]) > 90 || fabsf(rl[1]) > 90 || fabsf(rl[2]) > 90) continue;
                    if (fabsf(rr[0]) > 90 || fabsf(rr[1]) > 90 || fabsf(rr[2]) > 90) continue;
                    if (!strict)
                    {
                        float n1[3];
                        if (!ReadRaw(gb + 0xB8 + 0x60, n1, sizeof(n1))) continue;
                        if (!(n1[0] >= 25.0f && n1[0] <= 600.0f && n1[1] >= 20.0f && n1[1] <= 170.0f)) continue;
                    }
                    out.push_back(gb);
                    if ((int)out.size() >= 600) break;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
        if ((int)out.size() >= 600) break;
    }
}

static void ScanClassObjects(unsigned long long cls, FILE* f, int* hitsOut, int* plausibleOut)
{
    int hits = 0, plausible = 0;
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE &&
                  (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 &&
                  size <= (8ull << 20) && size >= 0x70;
        if (ok)
        {
            __try
            {
                const unsigned long long* q = (const unsigned long long*)base;
                for (unsigned long long i = 0; i + 0x70 <= size; i += 8)
                {
                    if (q[i / 8] != cls) continue;
                    hits++;
                    float t[3];
                    if (ReadRaw(base + i + 0x60, t, sizeof(t)))
                    {
                        if (t[0] >= 20.0f && t[0] <= 700.0f && t[1] >= 10.0f && t[1] <= 180.0f)
                        {
                            plausible++;
                            if (plausible <= 12)
                                fprintf(f, "   obj 0x%llX range=%.1f angle=%.1f aspect=%.2f\n",
                                        base + i, t[0], t[1], t[2]);
                        }
                    }
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
    }
    *hitsOut = hits;
    *plausibleOut = plausible;
}

static void DumpClassInfo()
{
    g_dumpIndex++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\cls-dump-%02d.txt", g_dir, g_dumpIndex);
    FILE* f = fopen(path, "w");
    if (!f) return;
    setvbuf(f, NULL, _IONBF, 0);

    std::vector<unsigned long long> groups;
    ScanGroups(groups);
    fprintf(f, "# class-pointer test, %d head-light records found\n", (int)groups.size());
    LogLine("records=%d", (int)groups.size());

    // what lives in front of the range triple?
    for (size_t i = 0; i < groups.size() && i < 8; i++)
    {
        BYTE head[0x60];
        if (!ReadRaw(groups[i], head, sizeof(head))) continue;
        fprintf(f, "\nREC 0x%llX\n", groups[i]);
        for (int k = 0; k < 0x60; k += 16)
        {
            fprintf(f, "  +%02X:", k);
            for (int b = 0; b < 16; b++) fprintf(f, " %02X", head[k + b]);
            fprintf(f, "\n");
        }
        unsigned long long v0 = *(const unsigned long long*)head;
        fprintf(f, "  qword@+0x00 = 0x%llX\n", v0);
    }

    // try the first record's +0x00 as a class pointer and count matching objects
    if (!groups.empty())
    {
        unsigned long long cls = 0;
        if (ReadRaw(groups[0], &cls, 8) && cls > 0x10000ULL && cls < 0x7FFFFFFFFFFFULL)
        {
            fprintf(f, "\n## scanning for objects with first qword == 0x%llX\n", cls);
            int hits = 0, plausible = 0;
            ScanClassObjects(cls, f, &hits, &plausible);
            fprintf(f, "  objects with that class pointer: %d, plausible head-light records: %d\n", hits, plausible);
            LogLine("class=0x%llX objects=%d plausible=%d", cls, hits, plausible);
        }
        else
        {
            fprintf(f, "\n  first qword does not look like a pointer (0x%llX)\n", cls);
            LogLine("no class pointer at +0x00");
        }
    }
    fclose(f);
    LogLine("class dump #%d written: %s", g_dumpIndex, path);
}

static DWORD WINAPI Worker(LPVOID)
{
    bool prev = false;
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        bool down = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
        if (down && !prev) { LogLine("F10 -> class test"); DumpClassInfo(); }
        prev = down;
        Sleep(50);
    }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE mod, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(mod);
        GetModuleFileNameA(mod, g_dir, MAX_PATH);
        char* s = strrchr(g_dir, '\\');
        if (s) *s = 0;
        char lp[MAX_PATH];
        sprintf_s(lp, "%s\\BeamProbe.log", g_dir);
        g_log = fopen(lp, "a");
        LogLine("---- probe5 loaded ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe5 unloaded ----");
        if (g_log) { fclose(g_log); g_log = NULL; }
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