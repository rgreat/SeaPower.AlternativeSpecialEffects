using System;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AlternativeSpecialEffects
{
    /// <summary>
    /// A gun shell does not fly by physics: Projectile.MoveProjectile moves it along a script (straight in the horizontal plane, a parabola in height) and turns its
    /// object to the direction of the last step. But for the first half second the game turns it to the angle of the barrel's fire solution (_initialPitch)
    /// instead, and the heading is always the initial one. The solution vector (ballistics with drag) and the scripted path are two different calculations, so
    /// the tracer can leave at another vertical angle than the path it then follows. Option Guns/TracerPitchFix: after every step the vertical angle of the
    /// shell's object is set from the real step (the heading and the roll stay as the game has them), for the first half second only: after that the game's own angle comes from the step.
    /// </summary>
    static class TracerPitch
    {
        static Func<object, GameObject> _obj;      // ProjectileInstance._object
        static FieldInfo _objField, _lastField, _instField;
        static Func<object, Vector3> _last;        // Projectile._lastPos
        static Func<object, object> _inst;         // Projectile._projectileInstance
        // the game's own flight script (fields of Projectile), read for the first moments of a shot
        static FieldInfo _fFire, _fTo, _fCan, _fReached, _fIV, _fGrav, _fStart, _fMaxH, _fMaxT, _fToFrom, _fStartGeo, _fAimGeo;
        static MethodInfo _geoToUnity;
        static Func<object, double> _fireT;         // Projectile._fireTime
        static Func<double> _clock;                 // Projectile.FlightClock
        static bool _haveScript;
        static int _cut, _total; static float _maxDiff, _lastGame, _lastPath, _traceAt;

        public static bool Init(Harmony harmony, Assembly asm)
        {
            var tProj = asm.GetType("SeaPower.Projectile");
            var tInst = asm.GetType("SeaPower.ProjectileInstance");
            if (tProj == null || tInst == null) return false;
            var move = tProj.GetMethod("MoveProjectile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            _lastField = tProj.GetField("_lastPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _instField = tProj.GetField("_projectileInstance", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _objField = tInst.GetField("_object", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (move == null || _lastField == null || _instField == null || _objField == null || _lastField.FieldType != typeof(Vector3) || _objField.FieldType != typeof(GameObject)) return false;
            // compiled getters (the patch runs for every shell every step); plain reflection if they cannot be built
            try
            {
                var p = Expression.Parameter(typeof(object), "o");
                _obj = Expression.Lambda<Func<object, GameObject>>(Expression.Field(Expression.Convert(p, tInst), _objField), p).Compile();
                _last = Expression.Lambda<Func<object, Vector3>>(Expression.Field(Expression.Convert(p, tProj), _lastField), p).Compile();
                _inst = Expression.Lambda<Func<object, object>>(Expression.Convert(Expression.Field(Expression.Convert(p, tProj), _instField), typeof(object)), p).Compile();
            }
            catch { _obj = null; _last = null; _inst = null; }
            try
            {
                BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                _fFire = tProj.GetField("_fireTime", bf); _fTo = tProj.GetField("_toTargetTime", bf); _fCan = tProj.GetField("_canReachMaxHeight", bf);
                _fReached = tProj.GetField("_maxHeightReached", bf); _fIV = tProj.GetField("_initialVelocity", bf); _fGrav = tProj.GetField("_gravity", bf);
                _fStart = tProj.GetField("_startPosition", bf); _fMaxH = tProj.GetField("_maxHeight", bf); _fMaxT = tProj.GetField("_maxHeightReachedTime", bf);
                _fToFrom = tProj.GetField("_toTargetTimeFromMaxHeight", bf); _fStartGeo = tProj.GetField("_startGeoPosition", bf); _fAimGeo = tProj.GetField("_projectileAimGeoPosition", bf);
                var clock = tProj.GetProperty("FlightClock", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _geoToUnity = _fStartGeo?.FieldType.GetMethod("ToUnity", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (clock != null) _clock = (Func<double>)Delegate.CreateDelegate(typeof(Func<double>), clock.GetGetMethod(true));
                _haveScript = _clock != null && _geoToUnity != null && _fFire != null && _fTo != null && _fCan != null && _fReached != null && _fIV != null && _fGrav != null &&
                              _fStart != null && _fMaxH != null && _fMaxT != null && _fToFrom != null && _fStartGeo != null && _fAimGeo != null &&
                              _fAimGeo.FieldType == _fStartGeo.FieldType && _geoToUnity.ReturnType == typeof(Vector3);
            }
            catch { _haveScript = false; }
            try { if (_haveScript) { var po = Expression.Parameter(typeof(object), "o"); _fireT = Expression.Lambda<Func<object, double>>(Expression.Field(Expression.Convert(po, tProj), _fFire), po).Compile(); } } catch { _fireT = null; }
            try { if (!ShellPath.Init(harmony, asm, move)) AsePlugin.TraceLine("WARN Shell path: game members not found."); } catch (Exception e) { AsePlugin.TraceLine("WARN Shell path failed: " + e.Message); }
            var fire = tProj.GetMethod("fire", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(Vector3) }, null);
            if (fire != null && _haveScript) harmony.Patch(fire, postfix: new HarmonyMethod(typeof(TracerPitch).GetMethod(nameof(FirePostfix), BindingFlags.Static | BindingFlags.NonPublic)));
            harmony.Patch(move, postfix: new HarmonyMethod(typeof(TracerPitch).GetMethod(nameof(Postfix), BindingFlags.Static | BindingFlags.NonPublic)));
            return true;
        }

        // The vertical angle of the game's own flight script (the one MoveProjectile follows) at the moment num seconds after the shot: the secant over
        // a short time ahead, from the same formulas the game moves the shell by. Needed for the first step, which has no length yet (the game starts at
        // 1e-5 of the way and the height at exactly the start height, so the step looks flat), and at the moment of the shot itself.
        static bool ScriptPitch(object proj, out float eulerX)
        {
            eulerX = 0f;
            if (!_haveScript) return false;
            double T = (double)_fTo.GetValue(proj);
            if (T < 0.05) return false;
            double fire = (double)_fFire.GetValue(proj);
            double num = _clock() - fire; if (num < 0) num = 0;
            Vector3 a = (Vector3)_geoToUnity.Invoke(_fStartGeo.GetValue(proj), null);
            Vector3 aim = (Vector3)_geoToUnity.Invoke(_fAimGeo.GetValue(proj), null);
            float hs = new Vector2(aim.x - a.x, aim.z - a.z).magnitude / (float)T;     // the horizontal speed along the script
            if (hs < 1e-4f) return false;
            float g = ((Vector3)_fGrav.GetValue(proj)).y;
            Vector3 s0 = (Vector3)_fStart.GetValue(proj), iv = (Vector3)_fIV.GetValue(proj);
            bool can = (bool)_fCan.GetValue(proj), reached = (bool)_fReached.GetValue(proj);
            float maxH = (float)_fMaxH.GetValue(proj); double maxT = (double)_fMaxT.GetValue(proj), toFrom = (double)_fToFrom.GetValue(proj);
            Func<double, float> Y = t =>
            {
                float f = (float)t;
                if (can && !reached) return s0.y + iv.y * f - 0.5f * g * f * f;                       // the climb: a parabola from the muzzle speed
                if (can)                                                                               // after the top (or a shot downward): eased to the aim point
                {
                    float k = toFrom > 1e-6 ? (float)((fire + t - maxT) / toFrom) : 1f; k *= k; if (k < 1e-5f) k = 1e-5f;
                    return Mathf.Lerp(maxH, aim.y, k);
                }
                float ty = Mathf.Lerp(a.y, aim.y, f / (float)T);                                       // otherwise a straight line plus the sag of gravity
                float rest = (float)(T - t);
                return rest > 0f ? ty + 0.5f * g * f * rest : ty;
            };
            double tau = Math.Min(0.1, T * 0.25);
            float slope = (Y(num + tau) - Y(num)) / (float)tau;
            eulerX = -Mathf.Atan2(slope, hs) * Mathf.Rad2Deg;
            return !float.IsNaN(eulerX);
        }

        // at the moment of the shot: the game has just turned the shell to the barrel's solution vector, turn it to the script instead
        static void FirePostfix(object __instance)
        {
            try
            {
                var a = AsePlugin.Active; if (a == null) return;
                try { ShellPath.Apply(__instance); } catch (Exception ex) { AsePlugin.TraceLine("ShellPath: " + ex.Message); }      // the option inside; before the angle is read from the script
                if (a._tracerPitch == null || !a._tracerPitch.Value || ShellPath.IsReshaped(__instance)) return;      // a reshaped shot leaves along the barrel's angle already
                object pi = _inst != null ? _inst(__instance) : _instField.GetValue(__instance);
                var go = pi == null ? null : (_obj != null ? _obj(pi) : _objField.GetValue(pi) as GameObject);
                if (go == null || !ScriptPitch(__instance, out float path)) return;
                var e = go.transform.eulerAngles;
                go.transform.eulerAngles = new Vector3(path, e.y, 0f);
            }
            catch (Exception ex) { AsePlugin.TraceLine("TracerPitch fire: " + ex.Message); }
        }

        // _lastPos is the position before this step (the game sets it right before moving the object)
        static void Postfix(object __instance)
        {
            try
            {
                var a = AsePlugin.Active; if (a == null || a._tracerPitch == null || !a._tracerPitch.Value) return;
                // the game turns the shell by the barrel's angle only for the first half second; after that its own angle comes from the step, as ours would
                double age = 0.0;
                if (_haveScript)
                {
                    age = _clock() - (_fireT != null ? _fireT(__instance) : (double)_fFire.GetValue(__instance));
                    if (age >= 0.5 || ShellPath.IsReshaped(__instance)) return;
                }
                object pi = _inst != null ? _inst(__instance) : _instField.GetValue(__instance);
                if (pi == null) return;
                var go = _obj != null ? _obj(pi) : _objField.GetValue(pi) as GameObject;
                if (go == null) return;
                Vector3 lastPos = _last != null ? _last(__instance) : (Vector3)_lastField.GetValue(__instance);
                var t = go.transform;
                Vector3 d = t.position - lastPos;
                float h2 = d.x * d.x + d.z * d.z;
                float path;
                // the first moments: the step is only a hair long (and flat), take the angle from the game's script itself
                if (_haveScript && age < 0.06 && ScriptPitch(__instance, out float sp)) path = sp;
                else
                {
                    if (h2 + d.y * d.y < 1e-6f) return;                 // no real step (the shell is being removed)
                    path = Mathf.Atan2(-d.y, Mathf.Sqrt(h2)) * Mathf.Rad2Deg;   // Unity: a positive x angle looks down
                }
                var e = t.eulerAngles;
                float game = Mathf.DeltaAngle(0f, e.x);
                float diff = Mathf.Abs(Mathf.DeltaAngle(game, path));
                if (diff < 0.05f) return;
                t.eulerAngles = new Vector3(path, e.y, 0f);
                _total++;
                if (diff > 2f)
                {
                    _cut++; if (diff > _maxDiff) { _maxDiff = diff; _lastGame = -game; _lastPath = -path; }
                    float now = Time.realtimeSinceStartup;
                    if (now - _traceAt > 30f)
                    {
                        _traceAt = now;
                        AsePlugin.TraceLine("tracer pitch: " + _cut + " shell steps turned by more than 2 deg since the last line (of " + _total + " corrected); the biggest: the game " +
                                            _lastGame.ToString("0.0") + " deg up, the path " + _lastPath.ToString("0.0") + " deg up (diff " + _maxDiff.ToString("0.0") + ")");
                        _cut = 0; _total = 0; _maxDiff = 0f;
                    }
                }
            }
            catch (Exception ex) { AsePlugin.TraceLine("TracerPitch: " + ex.Message); }
        }
    }
}
