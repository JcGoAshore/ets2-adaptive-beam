// ETS2AdaptiveBeam - in-process plugin DLL for Euro Truck Simulator 2 1.62
// Place in: <game>\bin\win_x64\plugins\   (game loads it automatically)
//
// Reads steering from the SCS telemetry shared memory and rotates the head-light
// beam groups of the player's vehicle every frame.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>
#include <vector>
#include <algorithm>
#include <string>

static const float kAngleTag = 65.0f;
static const float kAspectTag = 2.0f;
static const int   kRangeOff = 0x60;
static const int   kGroupOff = 0x20;
static const int   kGroupStride = 0xB8;
static const int   kGroupsPerUnit = 5;
static const int   kSteerOffset = 0x3BC;
static const int   kMaxGroups = 600;

// beam group: base points at the start of a beam group (its rot fields are at base+0x20)
struct Group
{
    unsigned long long base;
    float rotL[3];
    float rotR[3];
};

static const int kMaxRun = 8;

struct Unit
{
    Group groups[kMaxRun];
    int   n;
};

static volatile LONG g_run = 1;
static HANDLE        g_thread = NULL;
static HMODULE       g_self = NULL;

static float  g_maxYaw = 22.0f;
static float  g_smooth = 0.25f;
static int    g_enabled = 1;
static int    g_hotkey = VK_F8;
static int    g_recalKey = VK_F9;
static int    g_dryrun = 0;
static int    g_steerOffset = kSteerOffset;   // detected by the panel's steering calibration
static int    g_panelKey = VK_F6;            // opens the settings overlay
static bool   g_panelKeyDown = false;
static DWORD  g_startTick = 0;
static int    g_autoFails = 0;
static bool   g_manualCal = false;
static bool   g_calibManual = false;
static int    g_groupsMask = 0x1F;   // bit0 low, bit1 high, bit2 front aux, bit3 roof, bit4 front-roof
static int    g_verbose = 1;
static bool   g_wasEnabled = true;
static char   g_ini[MAX_PATH];
static FILETIME g_iniStamp = { 0, 0 };

static std::vector<Unit> g_units;
static HANDLE g_map = NULL;
static const BYTE* g_shm = NULL;
static int    g_lightOffLow = 0x62E;    // SCSTelemetry byte: 1 when low beam / head lights are on
static int    g_lightOffHigh = 0x62F;   // SCSTelemetry byte: 1 when high beam is available/on

static void LoadSettings();
static void ReloadIfChanged();
static bool ApplyYaw(const Unit& u, float yaw);
static float ReadSteering();
static void LaunchPanelIfConfigured(const char* args = "--overlay");

// ---------------------------------------------------------------- logging

static void Log(const char* fmt, ...)
{
    if (!g_verbose) return;
    char path[MAX_PATH];
    lstrcpynA(path, g_ini, MAX_PATH);
    char* dot = strrchr(path, '.');
    if (dot) lstrcpyA(dot, ".log");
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

// ---------------------------------------------------------------- ini

static bool ReadIniBool(const char* key, int def)
{
    return GetPrivateProfileIntA("beam", key, def, g_ini) != 0;
}

static float ReadIniFloat(const char* key, float def)
{
    char buf[64];
    GetPrivateProfileStringA("beam", key, "", buf, sizeof(buf), g_ini);
    if (!buf[0]) return def;
    return (float)atof(buf);
}

// "groups=11111" (low,high,front,roof,front-roof). Also accepts a plain int.
static int ReadGroupsMask()
{
    char buf[32];
    GetPrivateProfileStringA("beam", "groups", "", buf, sizeof(buf), g_ini);
    if (!buf[0]) return 0x1F;
    int mask = 0, n = 0;
    for (char* p = buf; *p && n < kGroupsPerUnit; ++p)
    {
        if (*p == '1') { mask |= (1 << n); n++; }
        else if (*p == '0') { n++; }
    }
    if (n == 0)
    {
        int v = atoi(buf);
        if (v > 0 && v <= 0x1F) return v;
        return 0x1F;
    }
    return mask ? mask : 0x1F;
}

static void WriteDefaults()
{
    char buf[32];
    if (GetPrivateProfileIntA("beam", "maxyaw", -1, g_ini) < 0)
    {
        sprintf_s(buf, "%.1f", g_maxYaw);
        WritePrivateProfileStringA("beam", "maxyaw", buf, g_ini);
        sprintf_s(buf, "%.2f", g_smooth);
        WritePrivateProfileStringA("beam", "smooth", buf, g_ini);
        WritePrivateProfileStringA("beam", "enabled", "1", g_ini);
        sprintf_s(buf, "%d", (int)VK_F8);
        WritePrivateProfileStringA("beam", "hotkey", buf, g_ini);
        sprintf_s(buf, "%d", (int)VK_F9);
        WritePrivateProfileStringA("beam", "recalhotkey", buf, g_ini);
    }
}

// ---------------------------------------------------------------- memory scan

static bool ReadFloats(unsigned long long addr, float* out, int count)
{
    __try
    {
        memcpy(out, (const void*)addr, (size_t)count * sizeof(float));
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

static void WriteFloats(unsigned long long addr, const float* v, int count)
{
    __try
    {
        memcpy((void*)addr, v, (size_t)count * sizeof(float));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

// Plausibility checks for one beam group. Tolerates modded head-lights whose
// range/angle/aspect differ from the stock 80-90 / 65 / 2 values.
static bool TriplePlausible(float range, float angle, float aspect)
{
    if (!(range >= 25.0f && range <= 600.0f)) return false;
    if (!(angle >= 20.0f && angle <= 170.0f)) return false;
    float a = aspect < 0 ? -aspect : aspect;
    if (!(a >= 0.2f && a <= 9.0f)) return false;
    return true;
}

static bool RotPlausible(float x, float y, float z)
{
    if (!(x > -90.0f && x < 90.0f)) return false;
    if (!(y > -90.0f && y < 90.0f)) return false;
    if (!(z > -90.0f && z < 90.0f)) return false;
    return true;
}

static bool GroupLooksLikeBeam(unsigned long long base)
{
    float t[3], rl[3], rr[3];
    if (!ReadFloats(base + kRangeOff, t, 3)) return false;
    if (!TriplePlausible(t[0], t[1], t[2])) return false;
    if (!ReadFloats(base + kGroupOff, rl, 3)) return false;
    if (!ReadFloats(base + kGroupOff + 12, rr, 3)) return false;
    if (!RotPlausible(rl[0], rl[1], rl[2])) return false;
    if (!RotPlausible(rr[0], rr[1], rr[2])) return false;
    return true;
}

// Fills rotL/rotR of one group; returns false if the group does not look valid.
static bool FillGroup(Group& g)
{
    float rotL[3], rotR[3];
    if (!ReadFloats(g.base + kGroupOff, rotL, 3)) return false;
    if (!ReadFloats(g.base + kGroupOff + 12, rotR, 3)) return false;
    if (!RotPlausible(rotL[0], rotL[1], rotL[2])) return false;
    if (!RotPlausible(rotR[0], rotR[1], rotR[2])) return false;
    memcpy(g.rotL, rotL, sizeof(rotL));
    memcpy(g.rotR, rotR, sizeof(rotR));
    return true;
}

// Rotates a unit by yaw degrees, always relative to the calibrated base angles.
// Rotates a unit by yaw degrees using the given group mask (relative to calibrated base angles).
static bool ApplyYawMasked(const Unit& u, float yaw, int mask)
{
    bool ok = true;
    for (int i = 0; i < u.n; i++)
    {
        if (i < kGroupsPerUnit && (mask & (1 << i)) == 0) continue;
        const Group& g = u.groups[i];
        if (!g.base) { ok = false; continue; }
        float l[3] = { g.rotL[0], g.rotL[1] + yaw, g.rotL[2] };
        float r[3] = { g.rotR[0], g.rotR[1] + yaw, g.rotR[2] };
        WriteFloats(g.base + kGroupOff, l, 3);
        WriteFloats(g.base + kGroupOff + 12, r, 3);
    }
    return ok;
}

// Rotates a unit by yaw degrees, always relative to the calibrated base angles.
static bool ApplyYaw(const Unit& u, float yaw)
{
    return ApplyYawMasked(u, yaw, g_groupsMask);
}

// Collects all beam-group addresses in the process.
static void ScanGroups(std::vector<unsigned long long>& out)
{
    out.clear();
    unsigned long long addr = 0;
    MEMORY_BASIC_INFORMATION mbi;
    int regionIdx = 0;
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

                    // stock head-lights (exactly 65 / 2) match even without the neighbour check
                    bool strict = (angle == 65.0f && aspect == 2.0f && range >= 40.0f && range <= 400.0f);
                    bool relaxed = (angle >= 20.0f && angle <= 170.0f) && (absAspect >= 0.2f && absAspect <= 9.0f) &&
                                   (range >= 25.0f && range <= 600.0f);
                    if (!strict && !relaxed) continue;

                    unsigned long long gb = base + off - kRangeOff;
                    if (!GroupLooksLikeBeam(gb)) continue;
                    if (!strict && !GroupLooksLikeBeam(gb + (unsigned long long)kGroupStride)) continue;
                    out.push_back(gb);
                    if ((int)out.size() >= kMaxGroups) break;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
            }
            if ((++regionIdx % 96) == 0) Sleep(1);   // stay out of the render thread's way
        }
        addr = base + size;
        if (addr <= base) break;
        if ((int)out.size() >= kMaxGroups) break;
    }
}

static bool UnitValid(const Unit& u)
{
    if (u.n <= 0) return false;
    for (int i = 0; i < u.n; i++)
    {
        if (!u.groups[i].base) return false;
        float v[3];
        if (!ReadFloats(u.groups[i].base + kRangeOff, v, 3)) return false;
        if (!TriplePlausible(v[0], v[1], v[2])) return false;
        if (!GroupLooksLikeBeam(u.groups[i].base)) return false;
    }
    return true;
}

// ---------------------------------------------------------------- screen sample

static const int kCapW = 128;
static const int kCapH = 72;

// Captures the whole screen as a small grayscale image.
static bool CaptureGray(std::vector<BYTE>& out)
{
    out.assign((size_t)kCapW * kCapH, 0);
    HDC dc = GetDC(NULL);
    if (!dc) return false;

    HDC mem = CreateCompatibleDC(dc);
    HBITMAP bmp = CreateCompatibleBitmap(dc, kCapW, kCapH);
    HGDIOBJ old = SelectObject(mem, bmp);

    // Only the part of the screen where the road (and therefore the beams) is.
    // Blitting a small region instead of the whole screen is ~30x cheaper and is
    // what removes the stutter during calibration.
    int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
    int sx = sw * 20 / 100, sy = sh * 38 / 100;
    int cw = sw * 60 / 100, ch = sh * 37 / 100;
    SetStretchBltMode(mem, HALFTONE);
    SetBrushOrgEx(mem, 0, 0, NULL);
    BOOL ok = StretchBlt(mem, 0, 0, kCapW, kCapH, dc, sx, sy, cw, ch, SRCCOPY);

    BITMAPINFO bi;
    ZeroMemory(&bi, sizeof(bi));
    bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bi.bmiHeader.biWidth = kCapW;
    bi.bmiHeader.biHeight = -kCapH;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    bi.bmiHeader.biCompression = BI_RGB;

    std::vector<BYTE> rgba((size_t)kCapW * kCapH * 4);
    int lines = ok ? GetDIBits(mem, bmp, 0, kCapH, rgba.data(), &bi, DIB_RGB_COLORS) : 0;

    SelectObject(mem, old);
    DeleteObject(bmp);
    DeleteDC(mem);
    ReleaseDC(NULL, dc);

    if (lines != kCapH) return false;
    for (size_t i = 0, j = 0; i < rgba.size(); i += 4, ++j)
        out[j] = (BYTE)((rgba[i] * 77 + rgba[i + 1] * 151 + rgba[i + 2] * 28) >> 8);
    return true;
}

// Mean absolute difference of the road band between two frames (0..255).
static double FrameDiff(const std::vector<BYTE>& a, const std::vector<BYTE>& b)
{
    if (a.size() != b.size() || a.empty()) return 0.0;
    int y0 = kCapH * 30 / 100, y1 = kCapH * 80 / 100;
    int x0 = kCapW * 8 / 100, x1 = kCapW * 92 / 100;
    double sum = 0; long n = 0;
    for (int y = y0; y < y1; y++)
    {
        const BYTE* pa = &a[(size_t)y * kCapW];
        const BYTE* pb = &b[(size_t)y * kCapW];
        for (int x = x0; x < x1; x++)
        {
            int d = (int)pa[x] - (int)pb[x];
            sum += d < 0 ? -d : d;
            n++;
        }
    }
    return n ? sum / n : 0.0;
}

static double ScreenBrightness()
{
    std::vector<BYTE> img;
    if (!CaptureGray(img)) return 0;
    double sum = 0;
    for (size_t i = 0; i < img.size(); i++) sum += img[i];
    return sum / img.size();
}

// ---------------------------------------------------------------- calibration

static void ClearUnits()
{
    // put every rotated group back before dropping the list
    for (size_t i = 0; i < g_units.size(); i++) ApplyYaw(g_units[i], 0.0f);
    g_units.clear();
}

static bool SceneStable(double& base)
{
    std::vector<BYTE> a, b, c;
    if (!CaptureGray(a)) return false;
    Sleep(120);
    if (!CaptureGray(b)) return false;
    Sleep(120);
    if (!CaptureGray(c)) return false;
    base = ScreenBrightness();
    double d1 = FrameDiff(a, b), d2 = FrameDiff(b, c);
    // rainfall on the windshield animates every frame, so this has to stay generous
    return d1 < 12.0 && d2 < 12.0;
}

// Class-pointer enumeration (no screen, no calibration).
// A head-light group record starts with a vtable pointer that lives inside the game
// module, and carries range/angle/aspect at +0x60. Every truck's head lights use that
// same class, so this finds them all - which is exactly what we need in order to stop
// depending on screen capture.
static int CollectRecords(unsigned long long modBase, unsigned long long modEnd,
                          unsigned long long* out, int max)
{
    int n = 0;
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
                    float range = *(const float*)(p + off);
                    float angle = *(const float*)(p + off + 4);
                    float aspect = *(const float*)(p + off + 8);
                    float aa = aspect < 0 ? -aspect : aspect;
                    if (!(range >= 25.0f && range <= 600.0f)) continue;
                    if (!(angle >= 45.0f && angle <= 115.0f)) continue;
                    if (!(aa >= 0.5f && aa <= 4.0f)) continue;
                    unsigned long long gb = base + off - kRangeOff;
                    // no vtable requirement: the records that actually drive the beams
                    // do not all start with one (verified by the earlier working build)
                    float rl[3];
                    memcpy(rl, (const void*)(gb + kGroupOff), sizeof(rl));
                    if (fabsf(rl[0]) > 90 || fabsf(rl[1]) > 90 || fabsf(rl[2]) > 90) continue;
                    out[n++] = gb;
                    if (n >= max) return n;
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

static void ScanTargets(){
    DWORD t0 = GetTickCount();
    HMODULE exe = GetModuleHandleA(NULL);
    if (!exe) return;
    unsigned long long modBase = (unsigned long long)exe;
    IMAGE_DOS_HEADER* dos = (IMAGE_DOS_HEADER*)exe;
    IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*)((BYTE*)exe + dos->e_lfanew);
    unsigned long long modEnd = modBase + nt->OptionalHeader.SizeOfImage;

    static unsigned long long recsBuf[20000];
    int nrec = CollectRecords(modBase, modEnd, recsBuf, 20000);
    std::vector<unsigned long long> recs(recsBuf, recsBuf + nrec);
    std::sort(recs.begin(), recs.end());
    g_units.clear();
    for (size_t i = 0; i < recs.size(); )
    {
        Unit u;
        ZeroMemory(&u, sizeof(u));
        size_t j = i;
        while (j < recs.size() && u.n < kMaxRun)
        {
            if (u.n > 0 && recs[j] - recs[j - 1] != (unsigned long long)kGroupStride) break;
            u.groups[u.n].base = recs[j];
            u.n++;
            j++;
        }
        if (u.n < 3) { i = j; continue; }   // single hits are almost always noise
        bool ok = true;
        for (int k = 0; k < u.n; k++)
            if (!FillGroup(u.groups[k])) { ok = false; break; }
        if (ok && u.n > 0) g_units.push_back(u);
        i = j;
    }
    Log("scan: %d records -> %d light runs (took %lu ms)", (int)recs.size(), (int)g_units.size(),
        (unsigned long)(GetTickCount() - t0));
}

static void Calibrate()
{
    DWORD calT0 = GetTickCount();

    // Cheap daylight check first: if the scene is bright, head-lights are not needed and
    // there is nothing to calibrate. Avoids a pointless full memory scan every minute
    // for players who start in broad daylight.
    {
        std::vector<BYTE> probe;
        if (CaptureGray(probe) && !probe.empty())
        {
            double sum = 0;
            for (size_t i = 0; i < probe.size(); i++) sum += probe[i];
            double lum = sum / probe.size();
            if (!g_calibManual && lum > 70.0)
            {
                Log("calibrate: daylight detected (luminance %.0f), skipped - press F9 if you drive with lights on", lum);
                return;
            }
        }
    }

    std::vector<unsigned long long> groups;
    ScanGroups(groups);

    // Build runs of groups that are physically contiguous (stride 0xB8).
    // A stock head-light unit has 5 groups, but modded lights may have more,
    // so we never assume a fixed count.
    std::vector<Unit> runs;
    for (size_t i = 0; i < groups.size(); )
    {
        Unit u;
        ZeroMemory(&u, sizeof(u));
        size_t j = i;
        while (j < groups.size() && u.n < kMaxRun)
        {
            if (u.n > 0 && groups[j] - groups[j - 1] != (unsigned long long)kGroupStride) break;
            u.groups[u.n].base = groups[j];
            u.n++;
            j++;
        }
        runs.push_back(u);
        i = j;
    }
    int units = (int)runs.size();
    Log("calibrate: %d groups, %d runs", (int)groups.size(), units);
    if (units <= 0) return;

    if (g_dryrun)
    {
        Log("calibrate: DRYRUN mode - scanning only, no memory writes");
        for (int u = 0; u < units && u < 8; u++)
        {
            float v[kGroupsPerUnit][3];
            bool ok = true;
            for (int i = 0; i < kGroupsPerUnit; i++)
                if (!ReadFloats(groups[u * kGroupsPerUnit + i] + kRangeOff, v[i], 3)) ok = false;
            if (ok)
                Log("  unit %d ranges: %.0f %.0f %.0f %.0f %.0f", u,
                    v[0][0], v[1][0], v[2][0], v[3][0], v[4][0]);
        }
        Log("calibrate: DRYRUN steering sample = %.3f", ReadSteering());
        return;
    }

    double base = 0;
    if (!SceneStable(base))
    {
        Log("calibrate: scene is moving, will retry (no writes done)");
        return;
    }

    struct Cand { int idx; double delta; };
    std::vector<Cand> cands;
    std::vector<Unit> tested;
    int unstable = 0;

    for (int u = 0; u < units; u++)
    {
        Unit t = runs[u];
        bool ok = true;
        for (int i = 0; i < t.n; i++)
            if (!FillGroup(t.groups[i])) { ok = false; break; }
        if (!ok) continue;
        if (t.n < 3) continue;
        {
            float t3[3];
            if (!ReadFloats(t.groups[0].base + kRangeOff, t3, 3)) continue;
            if (!(t3[0] >= 60.0f && t3[0] <= 130.0f)) continue;   // skip non head-light runs
        }

        std::vector<BYTE> f0, f1, f2;
        if (!CaptureGray(f0)) continue;
        ApplyYawMasked(t, 65.0f, 0x1F);
        Sleep(160);
        bool gotMid = CaptureGray(f1);
        ApplyYawMasked(t, 0.0f, 0x1F);
        Sleep(110);
        if (!gotMid || !CaptureGray(f2)) continue;

        double moved = FrameDiff(f0, f1);   // nudge + whatever else happened
        double drift = FrameDiff(f0, f2);   // whatever happened on its own (rain, traffic)
        double score = moved - drift;       // the part our nudge is responsible for
        if (score < 0) score = 0;
        if (drift > 30.0) { unstable++; continue; }   // scene really jumped, drop the sample

        Cand c; c.idx = (int)tested.size(); c.delta = score;
        cands.push_back(c);
        tested.push_back(t);
    }

    Log("calibrate: %d samples, %d unstable", (int)cands.size(), unstable);
    if (cands.empty()) return;
    if (unstable > cands.size() / 2)
    {
        Log("calibrate: too unstable, retry later");
        return;
    }

    // keep only units that stand out from the noise floor
    std::vector<double> ds;
    for (size_t i = 0; i < cands.size(); i++) ds.push_back(cands[i].delta);
    std::sort(ds.begin(), ds.end());
    double median = ds[ds.size() / 2];

    std::vector<Cand> sorted = cands;
    std::sort(sorted.begin(), sorted.end(), [](const Cand& a, const Cand& b) { return a.delta > b.delta; });
    int taken = 0;
    for (size_t i = 0; i < sorted.size() && taken < 8; i++)
    {
        double d = sorted[i].delta;
        if (d < 0.8) break;
        if (i > 0 && d < median * 2.0) break;      // must clearly exceed the noise floor
        const Unit& u = tested[sorted[i].idx];
        bool already = false;
        for (size_t k = 0; k < g_units.size(); k++)
            if (g_units[k].groups[0].base == u.groups[0].base) { already = true; break; }
        if (already) continue;
        g_units.push_back(u);
        float rr[kGroupsPerUnit] = { 0 };
        for (int g = 0; g < kGroupsPerUnit; g++)
        {
            float t3[3];
            if (ReadFloats(u.groups[g].base + kRangeOff, t3, 3)) rr[g] = t3[0];
        }
        Log("calibrate: unit idx %d delta=%.2f (median %.2f) ranges=%.0f/%.0f/%.0f/%.0f/%.0f",
            sorted[i].idx, d, median, rr[0], rr[1], rr[2], rr[3], rr[4]);
        taken++;
    }

    if (g_units.empty())
    {
        Log("calibrate: nothing stands out (best %.2f, median %.2f), retry later",
            sorted.empty() ? 0.0 : sorted[0].delta, median);
        return;
    }
    Log("calibrate: using %d unit(s), took %lu ms", (int)g_units.size(), (unsigned long)(GetTickCount() - calT0));
    (void)calT0;
}

// ---------------------------------------------------------------- shm steering

static bool OpenShm()
{
    if (g_shm) return true;
    if (!g_map) g_map = OpenFileMappingW(FILE_MAP_READ, FALSE, L"SCSTelemetry");
    if (!g_map) return false;
    g_shm = (const BYTE*)MapViewOfFile(g_map, FILE_MAP_READ, 0, 0, 16384);
    return g_shm != NULL;
}

static int ReadShmByte(int off)
{
    if (!g_shm || off < 0 || off > 16383) return -1;
    return (int)g_shm[off];
}

static float ReadSteering()
{
    if (!OpenShm() || !g_shm) return 0.0f;
    float v;
    __try
    {
        v = *(const float*)(g_shm + g_steerOffset);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0.0f;
    }
    if (v < -1.0f) v = -1.0f;
    if (v > 1.0f) v = 1.0f;
    return v;
}

// ---------------------------------------------------------------- worker

// Starts the settings panel (which also shows the in-game toasts) if the user
// registered one through the panel itself.
static void LaunchPanelIfConfigured(const char* args)
{
    size_t len = args ? strlen(args) : 0;
    char exe[MAX_PATH] = { 0 };
    GetModuleFileNameA(g_self, exe, MAX_PATH);
    char* slash = strrchr(exe, '\\');
    if (slash) *slash = 0;

    char cands[4][MAX_PATH];
    ZeroMemory(cands, sizeof(cands));
    GetPrivateProfileStringA("beam", "panel", "", cands[0], MAX_PATH, g_ini);
    sprintf_s(cands[1], MAX_PATH, "%s\\BeamOverlay.exe", exe);
    sprintf_s(cands[2], MAX_PATH, "%s\\BeamPanel.exe", exe);
    sprintf_s(cands[3], MAX_PATH, "%s\\..\\BeamOverlay.exe", exe);

    for (int i = 0; i < 4; i++)
    {
        if (!cands[i][0]) continue;
        if (GetFileAttributesA(cands[i]) == INVALID_FILE_ATTRIBUTES) continue;
        Log("launching panel: %s", cands[i]);
        char fullArgs[MAX_PATH];
        if (len > 0) _snprintf_s(fullArgs, sizeof(fullArgs), _TRUNCATE, "%s --pid %lu", args, GetCurrentProcessId());
        else _snprintf_s(fullArgs, sizeof(fullArgs), _TRUNCATE, "--hidden --pid %lu", GetCurrentProcessId());
        HINSTANCE r = ShellExecuteA(NULL, "open", cands[i], fullArgs, NULL, SW_SHOWNORMAL);
        if ((INT_PTR)r > 32) return;
        Log("panel launch failed (%lld)", (long long)r);
    }
    Log("panel not found (no panel= in ini, no BeamPanel.exe next to the plugin)");
}

// ---------------------------------------------------------------- diagnostics
// Dumps the memory around the beam groups so we can look for a data-level link
// from a beam group to its owning vehicle (the goal: identify the player truck
// without looking at the screen at all).
static bool ReadQwordRaw(unsigned long long addr, unsigned long long* out)
{
    __try { *out = *(const unsigned long long*)addr; return true; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

static bool ReadFloatsRaw(unsigned long long addr, float* out, int n)
{
    __try { memcpy(out, (const void*)addr, (size_t)n * sizeof(float)); return true; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

static void DumpDiagnostics()
{
    std::vector<unsigned long long> groups;
    ScanGroups(groups);
    Log("DIAG: %d groups", (int)groups.size());

    int shown = 0;
    for (size_t i = 0; i < groups.size() && shown < 10; i++)
    {
        unsigned long long b = groups[i];
        float t[3], rl[3], rr[3];
        if (!ReadFloats(b + kRangeOff, t, 3)) continue;
        if (!ReadFloats(b + kGroupOff, rl, 3)) continue;
        if (!ReadFloats(b + kGroupOff + 12, rr, 3)) continue;

        unsigned long long ptrs[6] = { 0 };
        for (int k = 0; k < 6; k++)
        {
            if (!ReadQwordRaw(b + 0x60 + k * 8, &ptrs[k])) ptrs[k] = 0;
        }
        Log("DIAG group %d base=0x%llX range=%.1f angle=%.1f aspect=%.2f rotL=(%.1f,%.1f,%.1f)",
            shown, b, t[0], t[1], t[2], rl[0], rl[1], rl[2]);
        Log("DIAG   qwords@+0x60: %llX %llX %llX %llX %llX %llX",
            ptrs[0], ptrs[1], ptrs[2], ptrs[3], ptrs[4], ptrs[5]);

        for (int k = 0; k < 6; k++)
        {
            unsigned long long p = ptrs[k];
            if (p < 0x10000ULL || p > 0x7FFFFFFFFFFFULL || (p & 7)) continue;
            float f[8];
            if (!ReadFloatsRaw(p, f, 8)) continue;
            Log("DIAG   ->[%d] 0x%llX: %.3f %.3f %.3f %.3f | %.3f %.3f %.3f %.3f",
                k, p, f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7]);
        }
        shown++;
    }
    Log("DIAG: end");
}

static DWORD WINAPI Worker(LPVOID)
{
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
    g_startTick = GetTickCount();
    Log("plugin thread started (pid=%lu)", GetCurrentProcessId());
    Sleep(8000);   // let the game finish loading before touching anything
    // the settings panel is opened on demand by the hotkey below, not automatically
    int fails = 0;

    // dedicated hotkey thread: the panel must open even while calibration is running
    CreateThread(NULL, 0, [](LPVOID) -> DWORD
    {
        bool prev = false;
        bool prevDiag = false;
        while (InterlockedCompareExchange(&g_run, 1, 1))
        {
            bool down = (GetAsyncKeyState(g_panelKey) & 0x8000) != 0;
            if (down && !prev) LaunchPanelIfConfigured("--toggle");
            prev = down;

            bool diag = (GetAsyncKeyState(VK_F10) & 0x8000) != 0;
            if (diag && !prevDiag) { Log("DIAG requested (F10)"); DumpDiagnostics(); }
            prevDiag = diag;

            Sleep(50);
        }
        return 0;
    }, NULL, 0, NULL);

    Log("ready: enabled=%d maxyaw=%.1f smooth=%.2f", g_enabled, g_maxYaw, g_smooth);
    LaunchPanelIfConfigured("--hidden");   // F6 only shows it
    LaunchPanelIfConfigured("--tray");   // background toast host, no window
    while (InterlockedCompareExchange(&g_run, 1, 1))
    {
        if (GetAsyncKeyState(g_hotkey) & 0x8000)
        {
            g_enabled = !g_enabled;
            Log("toggle: enabled=%d", g_enabled);
            if (!g_enabled) for (size_t i = 0; i < g_units.size(); i++) ApplyYaw(g_units[i], 0.0f);
            Sleep(300);
        }
        if (GetAsyncKeyState(g_recalKey) & 0x8000)
        {
            Log("manual recalibration requested (merging new units)");
            g_manualCal = true; g_autoFails = 0;
            Sleep(300);
        }
        if (!g_enabled)
        {
            if (g_wasEnabled)
            {
                g_wasEnabled = false;
                for (size_t i = 0; i < g_units.size(); i++) ApplyYaw(g_units[i], 0.0f);   // restore
                Log("disabled, beams restored");
            }
            Sleep(150);
            continue;
        }
        g_wasEnabled = true;

        if (g_units.empty())
        {
            // Factual check: no head lights -> nothing to calibrate. Read from telemetry,
            // so it works day or night and costs nothing.
            if (!g_manualCal && g_shm)
            {
                int lo = ReadShmByte(g_lightOffLow);
                if (lo == 0)
                {
                    static DWORD lastLog = 0;
                    DWORD now = GetTickCount();
                    if (now - lastLog > 60000)
                    {
                        lastLog = now;
                        Log("lights off (shm 0x%X=%d) - idle, press F9 to rescan", g_lightOffLow, lo);
                    }
                    Sleep(2000);
                    continue;
                }
            }

            g_calibManual = g_manualCal;
            Log(g_calibManual ? "rescan requested" : "auto rescan");
            g_manualCal = false;
            ScanTargets();          // class-pointer enumeration, no screen capture
            g_calibManual = false;
            if (g_units.empty())
            {
                fails++; g_autoFails++;
                int wait = 8000 + fails * 4000;
                if (wait > 60000) wait = 60000;
                Sleep(wait);
            }
            else
            {
                fails = 0;
                Sleep(300);
            }
            continue;
        }

        bool valid = true;
        for (size_t i = 0; i < g_units.size(); i++)
            if (!UnitValid(g_units[i])) { g_units.erase(g_units.begin() + i); i--; }
        if (!valid)
        {
            Log("units invalidated, recalibrating");
            ClearUnits();
            Sleep(300);
            continue;
        }

        float cur = 0.0f;
        DWORD lastReload = GetTickCount();
        while (InterlockedCompareExchange(&g_run, 1, 1) && g_enabled)
        {
            // leave the follow loop so the outer loop can toggle / recalibrate
            if (GetAsyncKeyState(g_hotkey) & 0x8000) break;
            if (GetAsyncKeyState(g_recalKey) & 0x8000) break;
            if (GetAsyncKeyState(g_panelKey) & 0x8000) break;   // let the outer loop open the panel

            if (GetTickCount() - lastReload > 1000)
            {
                lastReload = GetTickCount();
                ReloadIfChanged();
                if (!g_enabled) break;
                if (g_units.empty()) break;   // recalibration requested from the ini
            }
            float steer = ReadSteering();
            cur += (steer * g_maxYaw - cur) * g_smooth;
            for (size_t i = 0; i < g_units.size(); i++) ApplyYaw(g_units[i], cur);
            Sleep(16);
        }
        if (!g_enabled || g_units.empty())
        {
            // avoid burning CPU while waiting for the outer loop to act
            Sleep(120);
        }
    }
    return 0;
}

static void LoadSettings()
{
    GetModuleFileNameA(g_self, g_ini, MAX_PATH);
    char* dot = strrchr(g_ini, '.');
    if (dot) lstrcpyA(dot, ".ini");

    WriteDefaults();

    g_maxYaw = ReadIniFloat("maxyaw", 22.0f);
    if (g_maxYaw < 0.0f) g_maxYaw = 0.0f;
    if (g_maxYaw > 45.0f) g_maxYaw = 45.0f;
    g_smooth = ReadIniFloat("smooth", 0.25f);
    if (g_smooth < 0.05f) g_smooth = 0.05f;
    if (g_smooth > 1.0f) g_smooth = 1.0f;
    g_enabled = ReadIniBool("enabled", 1) ? 1 : 0;
    g_hotkey = GetPrivateProfileIntA("beam", "hotkey", VK_F8, g_ini);
    g_recalKey = GetPrivateProfileIntA("beam", "recalhotkey", VK_F9, g_ini);
    g_dryrun = ReadIniBool("dryrun", 0) ? 1 : 0;
}

static void ReloadIfChanged()
{
    WIN32_FILE_ATTRIBUTE_DATA fad;
    if (!GetFileAttributesExA(g_ini, GetFileExInfoStandard, &fad)) return;
    if (fad.ftLastWriteTime.dwLowDateTime == g_iniStamp.dwLowDateTime &&
        fad.ftLastWriteTime.dwHighDateTime == g_iniStamp.dwHighDateTime) return;
    g_iniStamp = fad.ftLastWriteTime;

    float maxyaw = ReadIniFloat("maxyaw", g_maxYaw);
    if (maxyaw >= 0.0f && maxyaw <= 45.0f) g_maxYaw = maxyaw;
    float sm = ReadIniFloat("smooth", g_smooth);
    if (sm >= 0.05f && sm <= 1.0f) g_smooth = sm;
    g_enabled = ReadIniBool("enabled", g_enabled) ? 1 : 0;
    g_hotkey = GetPrivateProfileIntA("beam", "hotkey", g_hotkey, g_ini);
    g_recalKey = GetPrivateProfileIntA("beam", "recalhotkey", g_recalKey, g_ini);
    g_dryrun = ReadIniBool("dryrun", g_dryrun) ? 1 : 0;
    g_groupsMask = ReadGroupsMask();
    g_panelKey = GetPrivateProfileIntA("beam", "panelkey", g_panelKey, g_ini);
    g_lightOffLow = GetPrivateProfileIntA("beam", "lightlow", g_lightOffLow, g_ini);
    g_lightOffHigh = GetPrivateProfileIntA("beam", "lighthigh", g_lightOffHigh, g_ini);
    int so = GetPrivateProfileIntA("beam", "steer_offset", g_steerOffset, g_ini);
    if (so >= 0 && so <= 16380 && (so % 4) == 0) g_steerOffset = so;
    if (GetPrivateProfileIntA("beam", "recalnow", 0, g_ini) != 0)
    {
        WritePrivateProfileStringA("beam", "recalnow", "0", g_ini);
        Log("rescan requested from the panel");
        g_units.clear();   // force a fresh structural scan on the next loop
    }
    Log("settings reloaded: maxyaw=%.1f smooth=%.2f enabled=%d", g_maxYaw, g_smooth, g_enabled);
}

BOOL APIENTRY DllMain(HMODULE mod, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_self = mod;
        DisableThreadLibraryCalls(mod);

        // Pin the module permanently: the game must never unload code that our worker
        // thread may still be executing (that caused an access-violation crash before).
        HMODULE pin = NULL;
        GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                           (LPCSTR)&DllMain, &pin);

        LoadSettings();
        Log("---- plugin loaded (DllMain) ----");
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        InterlockedExchange(&g_run, 0);
        if (g_thread) { WaitForSingleObject(g_thread, 1500); CloseHandle(g_thread); g_thread = NULL; }
        ClearUnits();
        if (g_shm) { UnmapViewOfFile(g_shm); g_shm = NULL; }
        if (g_map) { CloseHandle(g_map); g_map = NULL; }
        Log("---- plugin unloaded ----");
    }
    return TRUE;
}

// ---------------------------------------------------------------- SCS plugin entry points
// The game only keeps DLLs that export these; without scs_telemetry_init it unloads us.

extern "C" __declspec(dllexport) void scs_telemetry_init(unsigned int version, const void* params)
{
    Log("scs_telemetry_init(version=%u, params=%p)", version, params);
    if (!g_thread)
        g_thread = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
}

extern "C" __declspec(dllexport) void scs_telemetry_shutdown(void)
{
    Log("scs_telemetry_shutdown");
    InterlockedExchange(&g_run, 0);
    if (g_thread) { WaitForSingleObject(g_thread, 1500); CloseHandle(g_thread); g_thread = NULL; }
    ClearUnits();
}