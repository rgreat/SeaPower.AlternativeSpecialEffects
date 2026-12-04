using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlternativeSpecialEffects
{
    /// <summary>
    /// EXPERIMENT ([Experimental] HighQualityParticlesOrdering, off by default; Other > Experimental > High Quality Particles Ordering (SLOW!)): the sprites of the registered particle systems (fire columns, funnel smoke, every effect the game spawns:
    /// explosions, splashes) are drawn in ONE stream sorted by the distance of every SPRITE, not of whole systems.
    ///
    /// WHY. Unity sorts whole renderers (queue, sortingOrder, the distance to the bounds' centre): a 220 m fire column and an explosion inside it can never interleave, so the
    /// mod only chooses which one is drawn first (see FireSmoke.PreCull). Here the game's renderers are switched off (the systems keep simulating), every frame
    /// ParticleSystemRenderer.BakeMesh gives the sprites of each system (world space, billboarded to the camera, with the game's UVs and colours), all the quads are
    /// sorted far to near and drawn through a CommandBuffer (after the forward transparents), in runs of the same material. The materials are the game's own.
    ///
    /// LIMITS of the experiment: only the main camera sees the merged particles (the others - picture in picture - have the renderers off); only Billboard systems whose
    /// material is a transparent one (queue 3000) without trails take part (the others stay as they are); the merged sprites are drawn after ALL the game's transparents.
    /// </summary>
    static class ParticleMerge
    {
        public static Func<bool> On = () => false;
        static readonly HashSet<Material> Logged = new HashSet<Material>();
        /// <summary>Once per material: the passes of its shader. DrawMesh with pass -1 draws EVERY pass, the game's own rendering only those of the forward light modes.</summary>
        static void LogMaterial(Material m)
        {
            if (m == null || !Logged.Add(m)) return;
            try
            {
                var sb = new System.Text.StringBuilder("merged material '" + m.name + "' shader '" + m.shader.name + "' passes " + m.passCount + ":");
                for (int i = 0; i < m.passCount; i++) sb.Append(" [" + i + " '" + m.GetPassName(i) + "']");
                sb.Append(" keywords: " + string.Join(",", m.shaderKeywords));
                AsePlugin.TraceLine(sb.ToString());
            }
            catch (Exception e) { AsePlugin.TraceLine("merged material log: " + e.Message); }
        }
        /// <summary>[Experimental] FewerParticleDrawCalls (off by default): the regrouping of the sprites by material (see Frame).</summary>
        public static Func<bool> Regroup = () => false;

        sealed class Item { public ParticleSystemRenderer R; public ParticleSystem Ps; public bool Ours, Bad; public UnityEngine.Rendering.ShadowCastingMode Sh; public Vector3 Lo, Hi; public int N; public string Why = "not seen yet"; public MaterialPropertyBlock Mpb; }
        static readonly List<Item> Items = new List<Item>();
        static readonly Dictionary<ParticleSystemRenderer, Item> Known = new Dictionary<ParticleSystemRenderer, Item>();

        /// <summary>A renderer of a column / an effect takes part (when the option is on).</summary>
        public static void Add(Renderer r)
        {
            var p = r as ParticleSystemRenderer;
            if (p == null || Known.ContainsKey(p)) return;
            var ps = p.GetComponent<ParticleSystem>(); if (ps == null) return;
            var item = new Item { R = p, Ps = ps }; Known.Add(p, item); Items.Add(item);
        }

        public static void AddAll(GameObject go)
        {
            if (go == null) return;
            foreach (var r in go.GetComponentsInChildren<ParticleSystemRenderer>(true)) Add(r);
        }

        // ------------------------------------------------------------------------------------------------------------------------------------------ the frame
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct Vtx { public Vector3 P; public Color32 C; public Vector4 U0, U1, U2, U3; }
        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float32, 4),
        };

        // one system's baked sprites (arrays are reused from frame to frame - no garbage)
        sealed class Snap
        {
            public Material Mat; public MaterialPropertyBlock Mpb;
            public Vector3[] V = new Vector3[0]; public Color32[] C = new Color32[0]; public Vector4[][] U = { new Vector4[0], new Vector4[0], new Vector4[0], new Vector4[0] };
            public int Tok; public bool HasC; public bool[] HasUv = new bool[4]; public int Quads; public int[] Pat = { 0, 1, 2, 2, 3, 0 };
        }
        static readonly List<Snap> Snaps = new List<Snap>();
        static Vtx[] VB = new Vtx[4096]; static int[] IB = new int[6144];
        static float[] RX0 = new float[1024], RY0 = new float[1024], RX1 = new float[1024], RY1 = new float[1024]; static int[] QTok = new int[1024], Ord = new int[1024];
        const int Window = 64;   // how far back a sprite may move to join a run of its own material
        static readonly Dictionary<Material, int> MatTok = new Dictionary<Material, int>(); static int _tokSeq;
        static int _statRunsRaw; static double _msOrder;
        static float[] QKey = new float[1024]; static int[] QId = new int[1024]; static int[] QSys = new int[1024], QQ = new int[1024];
        static Mesh _bake, _out;
        static CommandBuffer _cb; static Camera _hooked; static int _frame;
        static int _statQuads, _statRuns, _statSystems; static double _msBake, _msSort, _msBuild;
        static readonly List<Vector3> _v = new List<Vector3>(); static readonly List<Vector4> _u = new List<Vector4>(); static readonly List<Color32> _c = new List<Color32>(); static readonly List<int> _t = new List<int>();

        public static string Stats()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return "merged particles " + (_hooked != null && _cb != null ? "on" : "off") + ": systems " + _statSystems + ", sprites " + _statQuads + ", runs " + _statRuns + " (" + _statRunsRaw + " before the regrouping)"
                + ", bake " + _msBake.ToString("0.0", ci) + " ms, sort " + _msSort.ToString("0.0", ci) + " ms, regroup " + _msOrder.ToString("0.0", ci) + " ms, build " + _msBuild.ToString("0.0", ci) + " ms";
        }

        /// <summary>For the draw-order dump: is this renderer drawn by the merged stream, and if not, why.</summary>
        public static string State(Renderer r)
        {
            var p = r as ParticleSystemRenderer; Item it;
            if (p == null || !Known.TryGetValue(p, out it)) return "not registered";
            return it.Ours ? "merged" : "native: " + it.Why;
        }
        /// <summary>The box of the sprites drawn by the merged stream in the last frame (the disabled renderer's own bounds are not valid); false = none.</summary>
        public static bool Box(Renderer r, out Bounds b, out int sprites)
        {
            b = default(Bounds); sprites = 0; var p = r as ParticleSystemRenderer; Item it;
            if (p == null || !Known.TryGetValue(p, out it) || !it.Ours || it.N == 0 || it.Lo.x > it.Hi.x) return false;
            b = new Bounds((it.Lo + it.Hi) * 0.5f, it.Hi - it.Lo); sprites = it.N; return true;
        }
        public static bool IsOurs(Renderer r) { var p = r as ParticleSystemRenderer; Item it; return p != null && Known.TryGetValue(p, out it) && it.Ours; }

        static bool Mergeable(Item it, out Material mat)
        {
            mat = null; var r = it.R;
            if (r == null || it.Ps == null) return false;
            if (it.Bad) return false;
            if (!r.gameObject.activeInHierarchy) { it.Why = "inactive"; return false; }
            // ONLY Billboard: the baked Stretch / Horizontal / Vertical billboards looked wrong (user, 2026-12-04, build 20261204.0348+: flat splash planes with visible
            // square edges and a pink disc at the start of a fire); the first test versions merged Billboard only and looked right
            var rm = r.renderMode;
            if (rm != ParticleSystemRenderMode.Billboard) { it.Why = "render mode " + rm; return false; }
            if (it.Ps.trails.enabled) { it.Why = "trails"; return false; }
            mat = r.sharedMaterial;
            if (mat == null || mat.shader == null) { it.Why = "no material"; return false; }
            if (mat.renderQueue < 3000 || mat.renderQueue > 3500) { it.Why = "queue " + mat.renderQueue; return false; }
            if (mat.shader.name.IndexOf("Distortion", StringComparison.OrdinalIgnoreCase) >= 0) { it.Why = "distortion"; return false; }
            return true;
        }

        /// <summary>The merged stream draws the sprites, the renderer itself must not: a renderer that casts shadows is kept on as ShadowsOnly (the smoke's shadow on the water
        /// stays, a disabled renderer casts none); one that does not cast is simply switched off.</summary>
        static void Take(Item it)
        {
            it.Sh = it.R.shadowCastingMode;
            if (it.Sh == UnityEngine.Rendering.ShadowCastingMode.Off) it.R.enabled = false; else it.R.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            it.Ours = true;
        }
        static void Give(Item it)
        {
            if (it.R != null) { it.R.shadowCastingMode = it.Sh; it.R.enabled = true; }
            it.Ours = false;
        }

        // The water's reflection is made by another camera: with the game's renderers off it would show no smoke. That camera gets the same command buffer (the sprites are
        // baked for the main camera, in a mirrored view the difference is small).
        static readonly HashSet<Camera> SeenCams = new HashSet<Camera>(); static readonly List<Camera> Attached = new List<Camera>();
        static bool IsReflection(Camera c) { return c.name.IndexOf("reflect", StringComparison.OrdinalIgnoreCase) >= 0; }

        /// <summary>Called for every camera that culls (not the main one).</summary>
        public static void OtherCamera(Camera cam)
        {
            if (cam == null) return;
            if (SeenCams.Add(cam)) AsePlugin.TraceLine("camera '" + cam.name + "' (not main): " + (cam.targetTexture == null ? "screen" : "texture " + cam.targetTexture.width + "x" + cam.targetTexture.height) + ", mask " + cam.cullingMask + ", depth " + cam.depth + ", enabled " + cam.enabled + (IsReflection(cam) ? " - gets the merged particles" : ""));
            if (!IsReflection(cam) || _cb == null || _hooked == null) return;
            if (!On()) return;
            if (!Attached.Contains(cam)) { cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _cb); Attached.Add(cam); }
        }

        public static void Restore()
        {
            foreach (var it in Items) if (it.Ours && it.R != null) Give(it);
            if (_hooked != null && _cb != null) { _hooked.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _cb); }
            foreach (var c in Attached) if (c != null && _cb != null) c.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _cb);
            Attached.Clear();
            _hooked = null; _statQuads = _statRuns = _statSystems = 0;
        }

        static void Grow<T>(ref T[] a, int n) { if (a.Length < n) Array.Resize(ref a, Math.Max(n, a.Length * 2)); }

        /// <summary>Before the main camera culls: bake, sort, record the draw calls.</summary>
        public static void Frame(Camera cam)
        {
            if (cam == null) return;
            if (!On()) { if (_hooked != null || Items.Exists(i => i.Ours)) Restore(); return; }
            if (_frame == Time.frameCount) return; _frame = Time.frameCount;
            var sw = Stopwatch.StartNew();
            if (_cb == null) _cb = new CommandBuffer { name = "ASE merged particles" };
            if (_hooked != cam) { if (_hooked != null) _hooked.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _cb); cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _cb); _hooked = cam; }
            if (_bake == null) { _bake = new Mesh(); _bake.name = "ASE bake"; _bake.MarkDynamic(); }
            if (_out == null) { _out = new Mesh(); _out.name = "ASE merged"; _out.indexFormat = IndexFormat.UInt32; _out.MarkDynamic(); }
            _cb.Clear();
            for (int i = Items.Count - 1; i >= 0; i--) if (Items[i].R == null) Items.RemoveAt(i);
            int sn = 0, nq = 0; Vector3 cp = cam.transform.position, fwd = cam.transform.forward;
            var vp = cam.projectionMatrix * cam.worldToCameraMatrix;
            MatTok.Clear(); _tokSeq = 0;
            foreach (var it in Items)
            {
                Material mat;
                if (!Mergeable(it, out mat)) { if (it.Ours) Give(it); continue; }
                if (!it.Ours) Take(it);
                if (it.Ps.particleCount == 0) continue;
                try { it.R.BakeMesh(_bake, cam, ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition); }
                catch { Give(it); continue; }
                int vc = _bake.vertexCount; if (vc < 4) continue;
                if (vc != it.Ps.particleCount * 4 && vc % 4 != 0) { it.Bad = true; it.Why = "baked mesh is not quads (" + vc + " vertices, " + it.Ps.particleCount + " particles)"; Give(it); continue; }
                it.Why = "merged";
                while (Snaps.Count <= sn) Snaps.Add(new Snap());
                var s = Snaps[sn];
                s.Mat = mat; s.Mpb = null; LogMaterial(mat);
                if (it.R.HasPropertyBlock()) { if (it.Mpb == null) it.Mpb = new MaterialPropertyBlock(); it.R.GetPropertyBlock(it.Mpb); s.Mpb = it.Mpb; }
                // one token per run-able kind: the same material without a property block joins; a system with its own block is a kind of its own
                if (s.Mpb != null) s.Tok = ++_tokSeq; else { int tk; if (!MatTok.TryGetValue(mat, out tk)) { tk = ++_tokSeq; MatTok[mat] = tk; } s.Tok = tk; }
                int q4 = vc / 4; s.Quads = q4; vc = q4 * 4;
                Grow(ref s.V, vc); _bake.GetVertices(_v); _v.CopyTo(0, s.V, 0, vc);
                s.HasC = _bake.HasVertexAttribute(VertexAttribute.Color);
                if (s.HasC) { Grow(ref s.C, vc); _bake.GetColors(_c); _c.CopyTo(0, s.C, 0, vc); }
                for (int ch = 0; ch < 4; ch++)
                {
                    s.HasUv[ch] = _bake.HasVertexAttribute(VertexAttribute.TexCoord0 + ch);
                    if (s.HasUv[ch]) { Grow(ref s.U[ch], vc); _bake.GetUVs(ch, _u); _u.CopyTo(0, s.U[ch], 0, vc); }
                }
                _bake.GetTriangles(_t, 0); if (_t.Count >= 6) { int b0 = Math.Min(_t[0], Math.Min(_t[1], Math.Min(_t[2], Math.Min(_t[3], Math.Min(_t[4], _t[5]))))); for (int j = 0; j < 6; j++) s.Pat[j] = _t[j] - b0; }
                Grow(ref QKey, nq + q4); Grow(ref QId, nq + q4); Grow(ref QSys, nq + q4); Grow(ref QQ, nq + q4);
                Grow(ref RX0, nq + q4); Grow(ref RY0, nq + q4); Grow(ref RX1, nq + q4); Grow(ref RY1, nq + q4); Grow(ref QTok, nq + q4);
                it.N = q4; it.Lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); it.Hi = -it.Lo;
                for (int q = 0; q < q4; q++)
                {
                    int b = 4 * q;
                    var c = (s.V[b] + s.V[b + 1] + s.V[b + 2] + s.V[b + 3]) * 0.25f; var d = c - cp;
                    it.Lo = Vector3.Min(it.Lo, c); it.Hi = Vector3.Max(it.Hi, c);
                    if (Vector3.Dot(d, fwd) < -(s.V[b] - c).magnitude) continue;   // behind the camera
                    QKey[nq] = d.sqrMagnitude; QId[nq] = nq; QSys[nq] = sn; QQ[nq] = q; QTok[nq] = s.Tok;
                    // the quad's rectangle on the screen (clip space / w): two sprites whose rectangles do not meet can be drawn in any order with the same picture
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue; bool ok = true;
                    for (int j = 0; j < 4; j++)
                    {
                        var v = s.V[b + j];
                        float w = vp.m30 * v.x + vp.m31 * v.y + vp.m32 * v.z + vp.m33;
                        if (w <= 0.001f) { ok = false; break; }
                        float x = (vp.m00 * v.x + vp.m01 * v.y + vp.m02 * v.z + vp.m03) / w, y = (vp.m10 * v.x + vp.m11 * v.y + vp.m12 * v.z + vp.m13) / w;
                        if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
                    if (!ok) { x0 = y0 = -1e9f; x1 = y1 = 1e9f; }   // crosses the camera plane: meets everything
                    RX0[nq] = x0 - 1e-4f; RY0[nq] = y0 - 1e-4f; RX1[nq] = x1 + 1e-4f; RY1[nq] = y1 + 1e-4f;
                    nq++;
                }
                sn++;
            }
            _msBake = sw.Elapsed.TotalMilliseconds; sw.Reset(); sw.Start();
            _statSystems = sn; _statQuads = nq;
            if (nq > 0) Array.Sort(QKey, QId, 0, nq);   // near -> far; drawn from the far end
            _msSort = sw.Elapsed.TotalMilliseconds; sw.Reset(); sw.Start();
            // far -> near. A sprite moves back past the ones that do not meet it on the screen, up to the last sprite of its own material (Window sprites at most):
            // the picture is the same, the runs of one material are longer, fewer draw calls
            Grow(ref Ord, nq); int m = 0, raw = 0, pt = -1, win = Regroup() ? Window : 0;
            for (int k = 0; k < nq; k++)
            {
                int id = QId[nq - 1 - k], tk = QTok[id];
                if (tk != pt) { raw++; pt = tk; }
                int at = m, lo = win == 0 ? m : Math.Max(0, m - win);
                for (int j = m - 1; j >= lo; j--)
                {
                    int e = Ord[j];
                    if (QTok[e] == tk) { at = j + 1; break; }
                    if (RX0[e] <= RX1[id] && RX0[id] <= RX1[e] && RY0[e] <= RY1[id] && RY0[id] <= RY1[e]) break;   // they meet: the order matters, stop here
                }
                if (at < m) Array.Copy(Ord, at, Ord, at + 1, m - at);
                Ord[at] = id; m++;
            }
            _statRunsRaw = raw; _msOrder = sw.Elapsed.TotalMilliseconds; sw.Reset(); sw.Start();
            // the vertex / index streams in the drawing order, the runs of one material become sub-meshes of ONE mesh
            Grow(ref VB, nq * 4); Grow(ref IB, nq * 6);
            int runs = 0; var runStart = RunStart; var runMat = RunMat; runStart.Clear(); runMat.Clear(); RunMpb.Clear();
            Snap prev = null;
            for (int k = 0; k < nq; k++)
            {
                int id = Ord[k]; var s = Snaps[QSys[id]]; int q = QQ[id], b = 4 * q, o = 4 * k;
                if (prev == null || !ReferenceEquals(prev.Mat, s.Mat) || (s.Mpb != null || prev.Mpb != null) && !ReferenceEquals(prev, s)) { runStart.Add(k); runMat.Add(s.Mat); RunMpb.Add(s.Mpb); runs++; }
                prev = s;
                for (int j = 0; j < 4; j++)
                {
                    VB[o + j].P = s.V[b + j];
                    VB[o + j].C = s.HasC ? s.C[b + j] : new Color32(255, 255, 255, 255);
                    VB[o + j].U0 = s.HasUv[0] ? s.U[0][b + j] : Vector4.zero; VB[o + j].U1 = s.HasUv[1] ? s.U[1][b + j] : Vector4.zero;
                    VB[o + j].U2 = s.HasUv[2] ? s.U[2][b + j] : Vector4.zero; VB[o + j].U3 = s.HasUv[3] ? s.U[3][b + j] : Vector4.zero;
                }
                int ib = 6 * k; for (int j = 0; j < 6; j++) IB[ib + j] = o + s.Pat[j];
            }
            if (nq > 0)
            {
                _out.Clear();
                _out.SetVertexBufferParams(nq * 4, Layout); _out.SetVertexBufferData(VB, 0, 0, nq * 4, 0, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
                _out.SetIndexBufferParams(nq * 6, IndexFormat.UInt32); _out.SetIndexBufferData(IB, 0, 0, nq * 6, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
                _out.subMeshCount = runs;
                for (int r = 0; r < runs; r++)
                {
                    int a0 = runStart[r], a1 = r + 1 < runs ? runStart[r + 1] : nq;
                    _out.SetSubMesh(r, new SubMeshDescriptor(a0 * 6, (a1 - a0) * 6, MeshTopology.Triangles), MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
                    _cb.DrawMesh(_out, Matrix4x4.identity, runMat[r], r, -1, RunMpb[r]);
                }
                _out.bounds = new Bounds(cp, new Vector3(1e5f, 1e5f, 1e5f));
            }
            _statRuns = runs; _msBuild = sw.Elapsed.TotalMilliseconds;
        }
        static readonly List<int> RunStart = new List<int>(); static readonly List<Material> RunMat = new List<Material>(); static readonly List<MaterialPropertyBlock> RunMpb = new List<MaterialPropertyBlock>();
    }
}
