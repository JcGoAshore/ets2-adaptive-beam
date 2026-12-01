// ETS2BeamProbe6 - strict class-pointer enumeration test.
// Requires the record to start with a real vtable pointer (inside the game module) and
// the range/angle/aspect triple at +0x60 to be plausible, then groups records by that
// class pointer and reports the range sequence of each group.
// Read-only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>
#include <vector>
#include <map>

static volatile LONG g_run = 1;
static char g_dir[MAX_PATH];
static int  g_id = 0;
static FILE* g_log = NULL;
static unsigned long long g_modBase = 0, g_modEnd = 0;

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

static bool CodePtr(unsigned long long v)
{
    return v >= g_modBase && v < g_modEnd && (v & 7) == 0;
}

// pass 1: find records with a real vtable at +0 and a plausible triple at +0x60
static int CollectStrict(unsigned long long* bases, unsigned long long* classes, int max)
{
    int n = 0;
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
                for (unsigned long long off = 0x60; off + 12 <= size; off += 8)
                {
                    float range = *(const float*)(p + off);
                    float angle = *(const float*)(p + off + 4);
                    float aspect = *(const float*)(p + off + 8);
                    float aa = aspect < 0 ? -aspect : aspect;
                    if (!(range >= 25.0f && range <= 600.0f)) continue;
                    if (!(angle >= 20.0f && angle <= 170.0f)) continue;
                    if (!(aa >= 0.2f && aa <= 9.0f)) continue;
                    unsigned long long gb = base + off - 0x60;
                    unsigned long long cls = 0;
                    if (!ReadRaw(gb, &cls, 8)) continue;
                    if (!CodePtr(cls)) continue;
                    float rl[3];
                    if (!ReadRaw(gb + 0x20, rl, sizeof(rl))) continue;
                    if (fabsf(rl[0]) > 90 || fabsf(rl[1]) > 90 || fabsf(rl[2]) > 90) continue;
                    bases[n] = gb;
                    classes[n] = cls;
                    if (++n >= max) return n;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
        if (n >= max) break;
    }
    return n;
}

static void RunTest()
{
    g_id++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\cls2-dump-%02d.txt", g_dir, g_id);
    FILE* f = fopen(path, "w");
    if (!f) return;
    setvbuf(f, NULL, _IONBF, 0);

    static unsigned long long bases[2000], classes[2000];
    int n = CollectStrict(bases, classes, 2000);
    fprintf(f, "# strict records (vtable at +0, plausible +0x60): %d\n", n);
    LogLine("strict records=%d", n);

    std::map<unsigned long long, std::vector<unsigned long long> > byClass;
    for (int i = 0; i < n; i++) byClass[classes[i]].push_back(bases[i]);

    fprintf(f, "distinct class pointers: %d\n", (int)byClass.size());
    for (std::map<unsigned long long, std::vector<unsigned long long> >::iterator it = byClass.begin();
         it != byClass.end(); ++it)
    {
        const std::vector<unsigned long long>& v = it->second;
        // only classes with a decent count are interesting
        fprintf(f, "\nCLASS 0x%llX  objects=%d\n", it->first, (int)v.size());
        int shown = 0;
        for (size_t k = 0; k < v.size() && shown < 12; k++, shown++)
        {
            float t[3], rl[3];
            if (!ReadRaw(v[k] + 0x60, t, sizeof(t))) continue;
            if (!ReadRaw(v[k] + 0x20, rl, sizeof(rl))) continue;
            fprintf(f, "  obj 0x%llX range=%.0f angle=%.0f aspect=%.2f rotL=(%.1f %.1f %.1f)\n",
                    v[k], t[0], t[1], t[2], rl[0], rl[1], rl[2]);
        }
        float t[3];
        if (ReadRaw(v[0] + 0x60, t, sizeof(t)))
            LogLine("class 0x%llX objects=%d first range=%.0f", it->first, (int)v.size(), t[0]);
    }
    fclose(f);
    LogLine("strict dump #%d written: %s", g_id, path);
}

static DWORD WINAPI Worker(LPVOID)
{
    bool prev = false;
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        bool down = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
        if (down && !prev) { LogLine("F10 -> strict class test"); RunTest(); }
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

        HMODULE exe = GetModuleHandleA(NULL);
        g_modBase = (unsigned long long)exe;
        IMAGE_DOS_HEADER* dos = (IMAGE_DOS_HEADER*)exe;
        IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*)((BYTE*)exe + dos->e_lfanew);
        g_modEnd = g_modBase + nt->OptionalHeader.SizeOfImage;
        LogLine("---- probe6 loaded, module 0x%llX-0x%llX ----", g_modBase, g_modEnd);
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe6 unloaded ----");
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