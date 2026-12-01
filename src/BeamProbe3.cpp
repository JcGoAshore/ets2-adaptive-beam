// ETS2BeamProbe3 - reflection-metadata probe.
// Follows the approach used by NecroCX Light Panel:
//   find the attribute name string ("low_beam_range") in the game image,
//   locate the reflection entry that references it, and dump the surrounding
//   structures so the class pointer / offsets / object size can be recovered.
// Read-only: no writes to game memory, no screen access.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <vector>
#include <algorithm>

static volatile LONG g_run = 1;
static char g_dir[MAX_PATH];
static int  g_dumpIndex = 0;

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

// find every occurrence of an ASCII string in committed readable memory
static int FindString(const char* needle, std::vector<unsigned long long>& hits, int maxHits)
{
    size_t nlen = strlen(needle);
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT &&
                  (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 &&
                  size <= (64ull << 20) && size > nlen;
        if (ok)
        {
            __try
            {
                const BYTE* p = (const BYTE*)base;
                const BYTE* end = p + size - nlen;
                for (const BYTE* q = p; q <= end; q = (const BYTE*)((const char*)q + 1))
                {
                    if (*q != (BYTE)needle[0]) continue;
                    if (memcmp(q, needle, nlen) != 0) continue;
                    hits.push_back((unsigned long long)q);
                    if ((int)hits.size() >= maxHits) return (int)hits.size();
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
    }
    return (int)hits.size();
}

struct Hit { unsigned long long where; unsigned long long value; };

static void FindPointerTo(unsigned long long target, std::vector<Hit>& out, int maxHits)
{
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE &&
                  (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 &&
                  size <= (16ull << 20) && size >= 8;
        if (ok)
        {
            __try
            {
                const unsigned long long* q = (const unsigned long long*)base;
                for (unsigned long long i = 0; i + 8 <= size; i += 8)
                {
                    if (q[i / 8] != target) continue;
                    out.push_back({ base + i, target });
                    if ((int)out.size() >= maxHits) return;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
    }
}

static void DumpReflection()
{
    g_dumpIndex++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\refl-dump-%02d.txt", g_dir, g_dumpIndex);
    FILE* f = fopen(path, "w");
    if (!f) return;

    const char* names[] = { "low_beam_range", "low_beam_color", "low_beam_left_rot", "roof_beam_range" };
    for (int ni = 0; ni < 4; ni++)
    {
        std::vector<unsigned long long> strHits;
        FindString(names[ni], strHits, 8);
        fprintf(f, "\n#### name '%s': %d string occurrence(s)\n", names[ni], (int)strHits.size());
        for (size_t si = 0; si < strHits.size(); si++)
        {
            fprintf(f, "  STR 0x%llX\n", strHits[si]);
            BYTE sctx[64] = { 0 };
            if (ReadRaw(strHits[si], sctx, sizeof(sctx))) HexDump(f, "   S", strHits[si], sctx, sizeof(sctx));

            std::vector<Hit> refs;
            FindPointerTo(strHits[si], refs, 24);
            fprintf(f, "  -> %d pointer reference(s)\n", (int)refs.size());
            for (size_t ri = 0; ri < refs.size() && ri < 12; ri++)
            {
                unsigned long long at = refs[ri].where;
                fprintf(f, "  XREF 0x%llX (holds the name pointer)\n", at);
                unsigned long long start = at > 0x80 ? at - 0x80 : 0;
                BYTE ctx[0x140] = { 0 };
                if (!ReadRaw(start, ctx, sizeof(ctx))) continue;
                HexDump(f, "   C", start, ctx, sizeof(ctx));

                // one level deeper: dump targets of pointers inside the window
                for (int k = 0; k + 8 <= (int)sizeof(ctx); k += 8)
                {
                    unsigned long long v = *(const unsigned long long*)(ctx + k);
                    if (v < 0x10000ULL || v > 0x7FFFFFFFFFFFULL || (v & 7)) continue;
                    BYTE deep[64];
                    if (!ReadRaw(v, deep, sizeof(deep))) continue;
                    fprintf(f, "   D 0x%llX (from C+0x%X):\n", v, k);
                    HexDump(f, "    ", v, deep, sizeof(deep));
                }
            }
        }
    }
    fclose(f);
    LogLine("reflection dump #%d written: %s", g_dumpIndex, path);
}

static DWORD WINAPI Worker(LPVOID)
{
    LogLine("probe3 thread started (pid=%lu)", GetCurrentProcessId());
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
        LogLine("---- probe3 loaded ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe3 unloaded ----");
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