// ETS2BeamProbe4 - fast reflection probe.
// NecroCX-style: find the attribute name strings in the game image, then the reflection
// entries referencing them. Scoped to the main module image + small heap regions so it
// finishes in a few seconds instead of scanning 13 GB.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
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

static bool ReadRaw(unsigned long long addr, void* out, size_t n)
{
    __try { memcpy(out, (const void*)addr, n); return true; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

static void HexDump(FILE* f, const char* tag, unsigned long long addr, const BYTE* d, int n)
{
    for (int i = 0; i < n; i += 16)
    {
        fprintf(f, "%s 0x%llX:", tag, addr + i);
        for (int b = 0; b < 16 && i + b < n; b++) fprintf(f, " %02X", d[i + b]);
        fprintf(f, "  |");
        for (int b = 0; b < 16 && i + b < n; b++)
        {
            BYTE c = d[i + b];
            fputc((c >= 32 && c < 127) ? c : '.', f);
        }
        fprintf(f, "|\n");
    }
}

struct Region { unsigned long long base, size; };

static void CollectRegions(std::vector<Region>& out, bool moduleOnly)
{
    if (moduleOnly)
    {
        HMODULE h = GetModuleHandleA(NULL);
        if (h)
        {
            out.push_back({ (unsigned long long)h, 0x4000000ULL });   // exe image is < 64 MB
        }
        return;
    }
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE &&
                  (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 &&
                  size <= (4ull << 20) && size >= 0x40;
        if (ok) out.push_back({ base, size });
        addr = base + size;
        if (addr <= base) break;
    }
}

static int FindStringIn(const std::vector<Region>& regs, const char* needle,
                        std::vector<unsigned long long>& hits, int maxHits)
{
    size_t nlen = strlen(needle);
    for (size_t r = 0; r < regs.size(); r++)
    {
        unsigned long long base = regs[r].base, size = regs[r].size;
        if (size <= nlen) continue;
        __try
        {
            const BYTE* p = (const BYTE*)base;
            const BYTE* end = p + size - nlen;
            for (const BYTE* q = p; q <= end; q++)
            {
                if (*q != (BYTE)needle[0]) continue;
                if (memcmp(q, needle, nlen) != 0) continue;
                hits.push_back((unsigned long long)q);
                if ((int)hits.size() >= maxHits) return (int)hits.size();
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { }
    }
    return (int)hits.size();
}

static void FindPointersTo(const std::vector<Region>& regs, unsigned long long target,
                           std::vector<unsigned long long>& out, int maxHits)
{
    for (size_t r = 0; r < regs.size(); r++)
    {
        unsigned long long base = regs[r].base, size = regs[r].size;
        if (size < 8) continue;
        __try
        {
            const unsigned long long* q = (const unsigned long long*)base;
            for (unsigned long long i = 0; i + 8 <= size; i += 8)
            {
                if (q[i / 8] != target) continue;
                out.push_back(base + i);
                if ((int)out.size() >= maxHits) return;
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { }
    }
}

static void DumpReflection()
{
    DWORD t0 = GetTickCount();
    g_dumpIndex++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\refl-dump-%02d.txt", g_dir, g_dumpIndex);
    FILE* f = fopen(path, "w");
    if (!f) { LogLine("cannot open %s", path); return; }
    setvbuf(f, NULL, _IONBF, 0);

    std::vector<Region> mod, heap;
    CollectRegions(mod, true);
    CollectRegions(heap, false);
    LogLine("regions: module=%d heap=%d", (int)mod.size(), (int)heap.size());

    const char* names[] = { "low_beam_range", "low_beam_color", "low_beam_left_rot", "roof_beam_range" };
    for (int ni = 0; ni < 4; ni++)
    {
        fprintf(f, "\n#### '%s'\n", names[ni]);
        std::vector<unsigned long long> hits;
        FindStringIn(mod, names[ni], hits, 4);
        FindStringIn(heap, names[ni], hits, 8);
        fprintf(f, "  string occurrences: %d\n", (int)hits.size());
        LogLine("  '%s': %d occurrences", names[ni], (int)hits.size());

        for (size_t si = 0; si < hits.size() && si < 6; si++)
        {
            fprintf(f, "  STR 0x%llX\n", hits[si]);
            std::vector<unsigned long long> refs;
            FindPointersTo(mod, hits[si], refs, 8);
            FindPointersTo(heap, hits[si], refs, 16);
            fprintf(f, "   refs: %d\n", (int)refs.size());
            for (size_t ri = 0; ri < refs.size() && ri < 8; ri++)
            {
                unsigned long long at = refs[ri];
                unsigned long long start = at > 0x60 ? at - 0x60 : 0;
                BYTE ctx[0xC0];
                if (!ReadRaw(start, ctx, sizeof(ctx))) continue;
                fprintf(f, "   XREF 0x%llX\n", at);
                HexDump(f, "    C", start, ctx, sizeof(ctx));
            }
        }
    }
    fclose(f);
    LogLine("reflection dump #%d done in %lu ms: %s", g_dumpIndex, (unsigned long)(GetTickCount() - t0), path);
}

static DWORD WINAPI Worker(LPVOID)
{
    LogLine("probe4 thread started");
    bool prev = false;
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        bool down = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
        if (down && !prev) { LogLine("F10 -> reflection dump"); DumpReflection(); }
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
        LogLine("---- probe4 loaded ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe4 unloaded ----");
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