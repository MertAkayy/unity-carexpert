using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// The car's factory body colour, without making a texture for every colour.
    /// Polygon Street Racer cars take their paint colour from the top half of a shared texture atlas; this makes a
    /// copy of that atlas with the top half in <see cref="Color"/> and gives it to this car's renderers only
    /// (a property block, so the shared material and the other cars are untouched). Lights, trim, interior and
    /// plates are in the bottom half and keep their colours. Cars with the same atlas and colour share one copy.
    /// Sprayed paint, sanding and the UV light work on top as before (this counts as factory paint).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class CarBodyColor : MonoBehaviour
    {
        [Tooltip("Off = the texture's own colour.")]
        [SerializeField] private bool useCustomColor;
        [SerializeField] private Color color = new(0.75f, 0.06f, 0.05f);
        [Tooltip("Renderers whose base texture name matches get the colour (the pack's car atlases).")]
        [SerializeField] private string texturePattern = @"^PolygonStreetRacer_Texture_\d+_[A-Z]$";
        [Tooltip("Where the body-colour area starts in the texture (V, from the bottom). The pack's atlases: 0.5.")]
        [Range(0f, 1f)] [SerializeField] private float bodyAreaStart = 0.5f;
        [Tooltip("Palette textures (Poly Universal Pack): on = every texel with the body colour, the colour at Body Uv, " +
                 "is recoloured instead of the area above Body Area Start. Set by the car builder.")]
        [SerializeField] private bool matchBodyColor;
        [Tooltip("UV of a texel that shows the body colour (with Match Body Color).")]
        [SerializeField] private Vector2 bodyUv;
        [Tooltip("Size limit of the recoloured copy (memory: 2048 ≈ 21 MB per colour).")]
        [SerializeField] private int maxTextureSize = 2048;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BodyColorId = Shader.PropertyToID("_BodyColor");
        private static readonly int BodyStartId = Shader.PropertyToID("_BodyStart");
        private static readonly int BodyMatchId = Shader.PropertyToID("_BodyMatch");
        private static readonly int BodyUvId = Shader.PropertyToID("_BodyUv");

        private sealed class Copy { public RenderTexture Texture; public int Users; }
        // key: source, colour, body area start (x1000), size limit, body texel (0 = by area, else packed UV + 1)
        private static readonly Dictionary<(Texture, Color32, int, int, int), Copy> Copies = new();
        private static Material _blit;

        private readonly List<(Renderer renderer, (Texture, Color32, int, int, int) key)> _applied = new();
        private bool _dirty;

        public bool UseCustomColor
        {
            get => useCustomColor;
            set { useCustomColor = value; Apply(); }
        }

        /// <summary>The body colour (setting it turns the custom colour on).</summary>
        public Color Color
        {
            get => color;
            set { color = value; useCustomColor = true; Apply(); }
        }

        /// <summary>The colour that is set, also while it isn't used.</summary>
        internal Color CustomColor => color;

        /// <summary>The colour the body shows now: the custom colour, or else the texture's own body colour.</summary>
        public Color CurrentColor
        {
            get
            {
                if (useCustomColor) return color;
                var source = FindSourceTexture();
                if (source == null) return color;
                return SampleColor(source, matchBodyColor ? bodyUv : new Vector2(0.5f, (1f + bodyAreaStart) * 0.5f));
            }
        }

        private Texture FindSourceTexture()
        {
            Regex rx;
            try { rx = new Regex(texturePattern); }
            catch (System.ArgumentException) { return null; }
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                var mat = r.sharedMaterial;
                if (mat == null) continue;
                int id = mat.HasProperty(BaseMapId) ? BaseMapId : mat.HasProperty(MainTexId) ? MainTexId : -1;
                var tex = id != -1 ? mat.GetTexture(id) : null;
                if (tex != null && rx.IsMatch(tex.name)) return tex;
            }
            return null;
        }

        /// <summary>One texel of a texture, read through the GPU (works on textures that aren't readable).</summary>
        private static Color SampleColor(Texture tex, Vector2 uv)
        {
            var rt = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, rt, Vector2.zero, uv); // scale 0: every pixel reads uv
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var read = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            read.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var c = read.GetPixel(0, 0);
            if (Application.isPlaying) Destroy(read); else DestroyImmediate(read);
            c.a = 1f;
            return c;
        }

        /// <summary>Same colour settings on another car (e.g. the test-drive copy).</summary>
        public void CopyTo(CarBodyColor target)
        {
            if (target == null) return;
            target.texturePattern = texturePattern;
            target.bodyAreaStart = bodyAreaStart;
            target.maxTextureSize = maxTextureSize;
            target.matchBodyColor = matchBodyColor;
            target.bodyUv = bodyUv;
            target.color = color;
            target.useCustomColor = useCustomColor;
            target.Apply();
        }

        private void OnEnable() => Apply();
        private void OnDisable() => Clear();
        private void OnValidate()
        {
            // applied a moment later: no textures are made inside OnValidate
            _dirty = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorApplication.delayCall += () => { if (this != null && _dirty) { _dirty = false; Apply(); } };
#endif
        }

        private void Update()
        {
            if (!_dirty) return;
            _dirty = false;
            Apply();
        }

        /// <summary>(Re)applies the colour to every matching renderer of the car.</summary>
        public void Apply()
        {
            Clear();
            if (!isActiveAndEnabled || !useCustomColor) return;

            Regex rx;
            try { rx = new Regex(texturePattern); }
            catch (System.ArgumentException) { return; }

            var block = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var mat = r.sharedMaterial;
                if (mat == null) continue;
                int id = mat.HasProperty(BaseMapId) ? BaseMapId : mat.HasProperty(MainTexId) ? MainTexId : -1;
                if (id == -1) continue;
                var source = mat.GetTexture(id);
                if (source == null || !rx.IsMatch(source.name)) continue;

                int texel = matchBodyColor
                    ? 1 + Mathf.RoundToInt(Mathf.Repeat(bodyUv.x, 1f) * 4096f) * 4097 + Mathf.RoundToInt(Mathf.Repeat(bodyUv.y, 1f) * 4096f)
                    : 0;
                var key = (source, (Color32)color, Mathf.RoundToInt(bodyAreaStart * 1000f), maxTextureSize, texel);
                var copy = Acquire(key);
                if (copy == null) continue;

                r.GetPropertyBlock(block);
                block.SetTexture(id, copy);
                r.SetPropertyBlock(block);
                _applied.Add((r, key));
            }
        }

        private void Clear()
        {
            var block = new MaterialPropertyBlock();
            foreach (var (r, key) in _applied)
            {
                var mat = r != null ? r.sharedMaterial : null;
                if (mat != null)
                {
                    // put the material's own texture back (other values in the block stay)
                    int id = mat.HasProperty(BaseMapId) ? BaseMapId : MainTexId;
                    r.GetPropertyBlock(block);
                    var source = mat.GetTexture(id);
                    if (source != null) block.SetTexture(id, source);
                    r.SetPropertyBlock(block);
                }
                Release(key);
            }
            _applied.Clear();
        }

        // ------------------------------------------------------------------ shared copies

        private RenderTexture Acquire((Texture source, Color32 color, int start, int max, int texel) key)
        {
            if (Copies.TryGetValue(key, out var existing) && existing.Texture != null)
            {
                existing.Users++;
                return existing.Texture;
            }

            if (_blit == null)
            {
                var shader = Shader.Find("Hidden/CarExpert/BodyRecolor");
                if (shader == null)
                {
                    Debug.LogWarning("[CarExpert] CarBodyColor: shader Hidden/CarExpert/BodyRecolor not found.");
                    return null;
                }
                _blit = new Material(shader) { name = "CarExpert Body Recolor", hideFlags = HideFlags.HideAndDontSave };
            }

            int max = Mathf.Max(64, key.max);
            float scale = Mathf.Min(1f, max / (float)Mathf.Max(key.source.width, key.source.height));
            var rt = new RenderTexture(Mathf.Max(1, Mathf.RoundToInt(key.source.width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(key.source.height * scale)), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = $"{key.source.name} body #{ColorUtility.ToHtmlStringRGB(key.color)}",
                useMipMap = true,
                autoGenerateMips = true,
                filterMode = key.source.filterMode,
                anisoLevel = Mathf.Max(1, key.source.anisoLevel),
                wrapMode = key.source.wrapMode,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();

            _blit.SetColor(BodyColorId, key.color);
            _blit.SetFloat(BodyStartId, key.start / 1000f);
            _blit.SetFloat(BodyMatchId, key.texel != 0 ? 1f : 0f);
            _blit.SetVector(BodyUvId, bodyUv);
            Graphics.Blit(key.source, rt, _blit);

            Copies[key] = new Copy { Texture = rt, Users = 1 };
            return rt;
        }

        private static void Release((Texture, Color32, int, int, int) key)
        {
            if (!Copies.TryGetValue(key, out var copy)) return;
            if (--copy.Users > 0) return;
            Copies.Remove(key);
            if (copy.Texture != null)
            {
                copy.Texture.Release();
                if (Application.isPlaying) Destroy(copy.Texture);
                else DestroyImmediate(copy.Texture);
            }
        }
    }
}
