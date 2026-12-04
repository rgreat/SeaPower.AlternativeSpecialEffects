using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AlternativeSpecialEffects
{
    /// <summary>
    /// Gun shells at the arc and the speed of the game's own fire table. The barrel's elevation, the time of flight and the gravity come from
    /// GunBallistics.FireTable (an integration WITH drag), but Projectile.MoveProjectile flies a script: constant horizontal speed (range / time) and a vertical
    /// parabola WITHOUT drag (apex = vy0^2 / 2g with vy0 = muzzle speed * sin(elevation)). Far shots therefore climb about twice as high and start about twice
    /// as steep as the table's shell, then drop. The end point and the time of flight are the same in both.
    ///
    /// Option Guns/ShellPathFix (read at every shot, so it can be switched in the game): right after Projectile.fire the numbers the script is built from
    /// (initial vertical speed, gravity, apex time/height) are replaced: the start is the barrel's angle, the apex is where the table's shell is nearest.
    ///
    /// Option Guns/ShellSpeedFix (on top of the first one, also read at every shot): the script walks its way as a function of num = FlightClock - _fireTime,
    /// at a constant speed. Before every step the shell's _fireTime is set so that num is the time at which the script is where the table's shell is at the real
    /// time (fast at first, slower later, as the drag does it); the descent's reference time (_maxHeightReachedTime) is moved the same way. The script still ends
    /// exactly at the aim point at the time of flight T, whatever the speed profile is.
    /// Only for surface fire with a table (drag > 0, the table gravity in use); air targets (chord path), lasers and everything else stay as they are.
    /// </summary>
    static class ShellPath
    {
        const float Dt = 0.05f;                  // the table's own integration step (GunBallistics.IntegrateShot)
        const float MPerUnit = 67.2f;            // 1 unit = 67.2 m
        const int WN = 64;                       // the speed profile: the way's fraction at 65 equal fractions of the time

        sealed class Warp { public double RealFire, T, NumA, Used; public bool Apex; public readonly float[] F = new float[WN + 1]; }
        sealed class RefCmp : IEqualityComparer<object> { public new bool Equals(object a, object b) { return ReferenceEquals(a, b); } public int GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); } }

        static FieldInfo _fPp, _fEffG, _fAir, _fCan, _fIV, _fGrav, _fStart, _fAimGeo, _fTo, _fTimeToMax, _fMaxH, _fMaxReached, _fStartGeo, _fFire, _fMaxT, _fToFrom;
        static FieldInfo _tG, _tK, _tV;
        static MethodInfo _getTable, _geoToUnity;
        static bool _ready, _warpReady;
        static Func<double> _clock;
        static Action<object, double> _setFire, _setMaxT;
        static Func<object, double> _getFire, _getToFrom;
        static Func<object, bool> _getReached;
        static readonly float[] _px = new float[20480], _py = new float[20480];     // the table's shell at every step (distance, height)
        static readonly ConditionalWeakTable<object, object> _reshaped = new ConditionalWeakTable<object, object>();
        static readonly Dictionary<object, Warp> _warps = new Dictionary<object, Warp>(new RefCmp());
        static int _done, _skipped, _warped, _fires; static float _traceAt;
        static string _last = "";

        public static bool Init(Harmony harmony, Assembly asm, MethodInfo move)
        {
            try
            {
                var tProj = asm.GetType("SeaPower.Projectile");
                var tGun = asm.GetType("SeaPower.GunBallistics");
                var tTab = tGun?.GetNestedType("FireTable", BindingFlags.Public | BindingFlags.NonPublic);
                if (tProj == null || tTab == null) return false;
                BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                _fPp = tProj.GetField("_pp", bf); _fEffG = tProj.GetField("_effectiveGravity", bf); _fAir = tProj.GetField("_isAirTarget", bf);
                _fCan = tProj.GetField("_canReachMaxHeight", bf); _fIV = tProj.GetField("_initialVelocity", bf); _fGrav = tProj.GetField("_gravity", bf);
                _fStart = tProj.GetField("_startPosition", bf); _fAimGeo = tProj.GetField("_projectileAimGeoPosition", bf); _fTo = tProj.GetField("_toTargetTime", bf);
                _fTimeToMax = tProj.GetField("_timeToMaxHeight", bf); _fMaxH = tProj.GetField("_maxHeight", bf); _fMaxReached = tProj.GetField("_maxHeightReached", bf);
                _fStartGeo = tProj.GetField("_startGeoPosition", bf); _fFire = tProj.GetField("_fireTime", bf); _fMaxT = tProj.GetField("_maxHeightReachedTime", bf);
                _fToFrom = tProj.GetField("_toTargetTimeFromMaxHeight", bf);
                _tG = tTab.GetField("_gravity", bf); _tK = tTab.GetField("_dragCoefficient", bf); _tV = tTab.GetField("_muzzleVelocity", bf);
                if (_fPp == null) return false;
                _getTable = tGun.GetMethod("GetTable", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { _fPp.FieldType }, null);
                _geoToUnity = _fAimGeo?.FieldType.GetMethod("ToUnity", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                _ready = _getTable != null && _geoToUnity != null && _fEffG != null && _fAir != null && _fCan != null && _fIV != null && _fGrav != null && _fStart != null &&
                         _fAimGeo != null && _fStartGeo != null && _fTo != null && _fTimeToMax != null && _fMaxH != null && _fMaxReached != null && _tG != null && _tK != null && _tV != null &&
                         _fEffG.FieldType == typeof(float) && _fTimeToMax.FieldType == typeof(float) && _fMaxH.FieldType == typeof(float) && _fTo.FieldType == typeof(double) &&
                         _fIV.FieldType == typeof(Vector3) && _fGrav.FieldType == typeof(Vector3) && _fStart.FieldType == typeof(Vector3) && _geoToUnity.ReturnType == typeof(Vector3) &&
                         _tG.FieldType == typeof(float) && _tK.FieldType == typeof(float) && _tV.FieldType == typeof(float);

                // the speed profile needs compiled accessors (the prefix runs for every shell at every step, reflection would be 10 times slower): without them no profile
                try
                {
                    var clock = tProj.GetProperty("FlightClock", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (_ready && clock != null && move != null && _fFire?.FieldType == typeof(double) && _fMaxT?.FieldType == typeof(double) && _fToFrom?.FieldType == typeof(double) && _fMaxReached.FieldType == typeof(bool))
                    {
                        _clock = (Func<double>)Delegate.CreateDelegate(typeof(Func<double>), clock.GetGetMethod(true));
                        var p = Expression.Parameter(typeof(object), "o"); var v = Expression.Parameter(typeof(double), "v");
                        var pc = Expression.Convert(p, tProj);
                        _setFire = Expression.Lambda<Action<object, double>>(Expression.Assign(Expression.Field(pc, _fFire), v), p, v).Compile();
                        _setMaxT = Expression.Lambda<Action<object, double>>(Expression.Assign(Expression.Field(pc, _fMaxT), v), p, v).Compile();
                        _getFire = Expression.Lambda<Func<object, double>>(Expression.Field(pc, _fFire), p).Compile();
                        _getToFrom = Expression.Lambda<Func<object, double>>(Expression.Field(pc, _fToFrom), p).Compile();
                        _getReached = Expression.Lambda<Func<object, bool>>(Expression.Field(pc, _fMaxReached), p).Compile();
                        harmony.Patch(move, prefix: new HarmonyMethod(typeof(ShellPath).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic)));
                        _warpReady = true;
                    }
                }
                catch (Exception e) { _warpReady = false; AsePlugin.TraceLine("WARN Shell speed: no compiled accessors (" + e.Message + "), the option stays off."); }
                return _ready;
            }
            catch { _ready = false; return false; }
        }

        // true if this shot was reshaped: its start is the barrel's angle, nothing to correct for the tracer
        public static bool IsReshaped(object proj) { object o; return _reshaped.TryGetValue(proj, out o); }

        // before every step of a shell with a speed profile: the script's clock is put where the table's shell is
        static void Prefix(object __instance)
        {
            if (_warps.Count == 0) return;
            Warp w; if (!_warps.TryGetValue(__instance, out w)) return;
            try
            {
                double now = _clock(), real = now - w.RealFire; if (real < 0) real = 0;
                double num;
                if (real >= w.T) num = real;                                  // past the aim point the script is the game's own
                else
                {
                    float r = (float)(real / w.T) * WN; int i = (int)r; if (i >= WN) i = WN - 1; float f = r - i;
                    num = w.T * (w.F[i] + (w.F[i + 1] - w.F[i]) * f);
                }
                _setFire(__instance, now - num);
                if (!w.Apex && _getReached(__instance)) { w.Apex = true; w.NumA = w.T - _getToFrom(__instance); }     // the game flagged the apex at the script's time num_a
                if (w.Apex) _setMaxT(__instance, now - (num - w.NumA));
                w.Used = now;
            }
            catch (Exception ex)
            {
                _warpReady = false; _warps.Clear();                    // no more profiles: the shells go on with the script's own clock
                AsePlugin.TraceLine("WARN Shell speed: " + ex.Message + "; the option stays off.");
            }
        }

        // called from the postfix of Projectile.fire, before the tracer angle is taken from the script
        public static void Apply(object proj)
        {
            _reshaped.Remove(proj);                     // pooled shells are reused
            _warps.Remove(proj);
            if (!_ready) return;
            var a = AsePlugin.Active; if (a == null || a._shellPath == null || !a._shellPath.Value) return;
            if ((bool)_fAir.GetValue(proj) || !(bool)_fCan.GetValue(proj) || (bool)_fMaxReached.GetValue(proj)) return;     // surface fire that climbs to an apex
            object ap = _fPp.GetValue(proj); if (ap == null) return;
            object table = _getTable.Invoke(null, new[] { ap }); if (table == null) return;
            float g = (float)_tG.GetValue(table), k = (float)_tK.GetValue(table), v0 = (float)_tV.GetValue(table);
            if (k <= 1e-9f || g <= 1e-6f || v0 <= 1e-4f || Mathf.Abs((float)_fEffG.GetValue(proj) - g) > 1e-6f) return;      // no table, or a shot not made from it
            Vector3 iv = (Vector3)_fIV.GetValue(proj);
            float spd = iv.magnitude; if (spd < 1e-4f) return;
            float el = Mathf.Asin(Mathf.Clamp(iv.y / spd, -1f, 1f));
            double T = (double)_fTo.GetValue(proj);
            if (el < 0.003f || T < 1.0 || T > 1000.0) return;

            // the table's own shell at this elevation: every step (distance, height), where it lands and when
            float vx = v0 * Mathf.Cos(el), vy = v0 * Mathf.Sin(el), x = 0f, y = 0f;
            float apexH = 0f, range = -1f, tof = -1f; bool apex = false; int n = 0;
            for (int i = 0; i < 20000; i++)
            {
                float s = Mathf.Sqrt(vx * vx + vy * vy);
                float vyPrev = vy;
                vx -= k * s * vx * Dt;
                vy -= (g + k * s * vy) * Dt;
                float px = x, py = y;
                x += vx * Dt; y += vy * Dt;
                if (!apex && vy <= 0f && vyPrev > 0f) { apexH = 1f; apex = true; }
                if (y < 0f && vy < 0f)
                {
                    float f = py / Mathf.Max(py - y, 1e-6f);
                    range = px + (x - px) * f; tof = (i + 1) * Dt - Dt * (1f - f); break;
                }
                if (n < _px.Length) { _px[n] = x; _py[n] = y; n++; }
            }
            if (!apex || range <= 1e-3f || apexH <= 1e-4f || n < 8) { _skipped++; return; }
            // The script walks the way at a constant speed (hs = distance / time) and climbs along one parabola to the apex, then falls along another to the aim
            // point, so its height along the way is two parabolas meeting at (sa, h). The start is fixed to the barrel's angle: vy0 = hs * tan(elevation),
            // so the shell leaves along the barrel and the game's own pitch for the first half second (the vector's elevation) is right. The apex's place sa is
            // then the only choice (h = vy0 * ta / 2 follows from it): the one with the smallest largest height error against the table's shell.
            // The end point does not depend on this: the script ends exactly at the aim point at T.
            Vector3 start = (Vector3)_fStart.GetValue(proj);
            Vector3 a0 = (Vector3)_geoToUnity.Invoke(_fStartGeo.GetValue(proj), null);
            Vector3 aim = (Vector3)_geoToUnity.Invoke(_fAimGeo.GetValue(proj), null);
            float hs = new Vector2(aim.x - a0.x, aim.z - a0.z).magnitude / (float)T;
            if (hs < 1e-4f) { _skipped++; return; }
            float vy0 = hs * Mathf.Tan(el), bestErr = float.MaxValue, bestSa = 0f;
            for (int si = 0; si <= 120; si++)
            {
                float sa = 0.3f + 0.005f * si, h = vy0 * sa * (float)T * 0.5f, err = 0f;
                for (int j = 3; j < n && err < bestErr; j += 4)
                {
                    float u = _px[j] / range; if (u >= 1f) break;
                    float m = u <= sa ? (u - sa) / sa : (u - sa) / (1f - sa);
                    float e = Mathf.Abs(h * (1f - m * m) - _py[j]); if (e > err) err = e;
                }
                if (err < bestErr) { bestErr = err; bestSa = sa; }
            }
            if (bestSa <= 0f) { _skipped++; return; }
            float sa1 = bestSa; double ta = sa1 * T;                      // the same fraction of the time as of the way
            apexH = vy0 * (float)ta * 0.5f;
            float gNew = vy0 / (float)ta;
            if (start.y + apexH < aim.y || ta > T - 0.1) { _skipped++; return; }       // the game would not have climbed to an apex here

            float vyOld = iv.y, apexOld = vyOld * vyOld / (2f * g);
            double realFire = 0.0;
            if (_warpReady)
            {
                try { realFire = _getFire(proj); }
                catch (Exception ex) { _warpReady = false; AsePlugin.TraceLine("WARN Shell speed: compiled accessor failed (" + ex.Message + "), the option stays off."); }
            }
            _fIV.SetValue(proj, new Vector3(iv.x, vy0, iv.z));
            _fGrav.SetValue(proj, new Vector3(0f, gNew, 0f));
            _fTimeToMax.SetValue(proj, (float)ta);
            _fMaxH.SetValue(proj, start.y + apexH);
            _reshaped.Add(proj, proj);
            _done++;

            // the speed profile: the table's way fraction at equal fractions of the time of flight (the game's T stands for the table's time)
            string speed = "";
            if (_warpReady && a._shellSpeed != null && a._shellSpeed.Value && tof > 0.1f)
            {
                Warp w; if (!_warps.TryGetValue(proj, out w)) { w = new Warp(); }
                w.RealFire = realFire; w.T = T; w.Apex = false; w.NumA = 0; w.Used = realFire;
                for (int j = 0; j <= WN; j++)
                {
                    float tau = tof * j / WN, xv;
                    float fi = tau / Dt - 1f;                              // step i is at (i + 1) * Dt
                    if (fi < 0f) xv = _px[0] * (tau / Dt);
                    else
                    {
                        int i0 = (int)fi;
                        if (i0 >= n - 1) { float t0 = n * Dt; xv = _px[n - 1] + (range - _px[n - 1]) * Mathf.Clamp01((tau - t0) / Mathf.Max(tof - t0, 1e-4f)); }
                        else xv = _px[i0] + (_px[i0 + 1] - _px[i0]) * (fi - i0);
                    }
                    float u = Mathf.Clamp01(xv / range); if (j > 0 && u < w.F[j - 1]) u = w.F[j - 1];
                    w.F[j] = u;
                }
                w.F[0] = 0f; w.F[WN] = 1f;
                _warps[proj] = w; _warped++;
                speed = ", speed " + (w.F[1] * WN * hs * MPerUnit).ToString("0") + " -> " + ((1f - w.F[WN - 1]) * WN * hs * MPerUnit).ToString("0") + " m/s (the game: " + (hs * MPerUnit).ToString("0") + ")";
            }
            if ((++_fires & 511) == 0 && _warps.Count > 0)               // forget shells that are not stepped any more
            {
                double now = _clock != null ? _clock() : 0.0; List<object> dead = null;
                foreach (var kv in _warps) if (now - kv.Value.Used > 300.0) (dead ?? (dead = new List<object>())).Add(kv.Key);
                if (dead != null) foreach (var o in dead) _warps.Remove(o);
            }
            _last = "range " + (range * MPerUnit / 1000f).ToString("0.0") + " km, elevation " + (el * Mathf.Rad2Deg).ToString("0.0") + " deg, time " + T.ToString("0.0") + " s, apex "
                    + (apexOld * MPerUnit).ToString("0") + " m -> " + (apexH * MPerUnit).ToString("0") + " m at " + (sa1 * 100f).ToString("0") + "% of the way, gravity "
                    + (g / 0.0148809375f).ToString("0.0") + " -> " + (gNew / 0.0148809375f).ToString("0.0") + " m/s2, largest height error " + (bestErr * MPerUnit).ToString("0") + " m" + speed;
            float nowReal = Time.realtimeSinceStartup;
            if (nowReal - _traceAt > 30f)
            {
                _traceAt = nowReal;
                AsePlugin.TraceLine("shell path: " + _done + " shot(s) reshaped to the table's arc since the last line (" + _skipped + " left as they were, " + _warped + " with the table's speed, " + _warps.Count + " flying); the last: " + _last);
                _done = 0; _skipped = 0; _warped = 0;
            }
        }
    }
}
