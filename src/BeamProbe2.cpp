// ETS2BeamProbe2 - reverse-reference probe.
// Finds every qword in private memory that points at a beam-group base address and dumps
// the surrounding structure. Two dumps (lights off / lights on) reveal which run belongs
// to the player's vehicle: its referrer changes state with the light switch.
//
// Read-only: never writes game memory, never touches the screen.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>
#include <vector>
#include <unordered_set>
#include <algorithm>

static const int kRangeOff = 0x60;
static const int kGroupOff = 0x20;
static const int kGroupStride = 0xB8;
static const int kMaxRun = 8;
static const int kMaxGroups = 600;
static const int kScanLimit = 1 << 20;      // only scan regions up to 1 MB for referrers
static const int kCtx = 96;                 // bytes of context before/after the pointer

static volatile LONG g_run = 1;
static HMODULE g_self = NULL;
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

// Collect beam-group base addresses with the same validation the plugin uses.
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
                    float rl[3], rr[3];
                    if (!ReadRaw(gb + kGroupOff, rl, sizeof(rl))) continue;
                    if (!ReadRaw(gb + kGroupOff + 12, rr, sizeof(rr))) continue;
                    if (fabsf(rl[0]) > 90 || fabsf(rl[1]) > 90 || fabsf(rl[2]) > 90) continue;
                    if (fabsf(rr[0]) > 90 || fabsf(rr[1]) > 90 || fabsf(rr[2]) > 90) continue;
                    if (!strict)
                    {
                        float n1[3];
                        if (!ReadRaw(gb + kGroupStride + kRangeOff, n1, sizeof(n1))) continue;
                        if (!(n1[0] >= 25.0f && n1[0] <= 600.0f && n1[1] >= 20.0f && n1[1] <= 170.0f)) continue;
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

static int ScanReferrers(const unsigned long long* arr, size_t n, FILE* f)
{
    int hits = 0;
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    while (VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) == sizeof(mbi))
    {
        unsigned long long base = (unsigned long long)mbi.BaseAddress;
        unsigned long long size = (unsigned long long)mbi.RegionSize;
        bool ok = mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE &&
                  mbi.Protect != PAGE_NOACCESS && (mbi.Protect & PAGE_GUARD) == 0 &&
                  size <= (unsigned long long)kScanLimit && size >= 8;
        if (ok)
        {
            __try
            {
                const unsigned long long* q = (const unsigned long long*)base;
                for (unsigned long long i = 0; i + 8 <= size; i += 8)
                {
                    unsigned long long v = q[i / 8];
                    if (!std::binary_search(arr, arr + n, v)) continue;
                    unsigned long long ptrAddr = base + i;
                    BYTE ctx[2 * kCtx];
                    if (!ReadRaw(ptrAddr - kCtx, ctx, sizeof(ctx))) continue;
                    fprintf(f, "R 0x%llX -> 0x%llX:", ptrAddr, v);
                    for (int b = 0; b < 2 * kCtx; b++) fprintf(f, " %02X", ctx[b]);
                    fprintf(f, "\n");
                    hits++;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER) { }
        }
        addr = base + size;
        if (addr <= base) break;
    }
    return hits;
}

static void DumpReferrers()
{
    g_dumpIndex++;
    char path[MAX_PATH];
    sprintf_s(path, "%s\\ref-dump-%02d.txt", g_dir, g_dumpIndex);
    FILE* f = fopen(path, "w");
    if (!f) return;

    std::vector<unsigned long long> groups;
    ScanGroups(groups);

    std::unordered_set<unsigned long long> bases;
    for (size_t i = 0; i < groups.size(); i++) bases.insert(groups[i]);

    fprintf(f, "# referrer dump %d, groups=%d\n", g_dumpIndex, (int)groups.size());
    for (size_t i = 0; i < groups.size(); i++)
    {
        float t[3];
        if (!ReadRaw(groups[i] + kRangeOff, t, sizeof(t))) continue;
        fprintf(f, "G 0x%llX range=%.1f angle=%.1f aspect=%.2f\n", groups[i], t[0], t[1], t[2]);
    }

    // scan small private regions for pointers into the group set
    std::vector<unsigned long long> sortedBases(bases.begin(), bases.end());
    std::sort(sortedBases.begin(), sortedBases.end());
    int hits = ScanReferrers(sortedBases.data(), sortedBases.size(), f);

    fclose(f);
    LogLine("ref dump #%d written: %s (groups=%d referrers=%d)", g_dumpIndex, path, (int)groups.size(), hits);
}

static DWORD WINAPI Worker(LPVOID)
{
    LogLine("probe2 thread started (pid=%lu)", GetCurrentProcessId());
    bool prev = false;
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        bool down = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
        if (down && !prev) { LogLine("F10 -> dumping referrers"); DumpReferrers(); }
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
        LogLine("---- probe2 loaded ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        LogLine("---- probe2 unloaded ----");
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