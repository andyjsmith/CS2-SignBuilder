using System.Collections.Generic;
using System.Linq;
using Colossal.IO.AssetDatabase;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SignBuilder.Assemblies
{
    /// <summary>
    /// Sign faces are alpha-tested (their corners are cut out), so they need the alpha-test variant of the material
    /// template the game draws them with, as the game's own alpha-tested assets have.
    ///
    /// HDRP draws an alpha-tested opaque material's GBuffer pass with ZTest Equal: it only shows where the depth prepass
    /// drew the same surface. The prepass covers the alpha-test render queues (2450 to 2500), and with decals on also
    /// the decal-receiving queues (2225 and up). Up to version 1.0.4 faces were built on the donor's plain template (queue
    /// 2225), which worked only while every object stayed in a decal-receiving queue. Since game 1.7 an object whose mesh
    /// has no decal layer (every prop, signs included) is moved down to the plain opaque queues
    /// (ManagedBatchSystem: MaterialKey.DisableDecalReceptionForUntargetedLayer), the prepass skips the faces, and they
    /// are never drawn: only the steel shows, and the faces appear only when hovered (the outline is a separate pass).
    /// On the alpha-test template (queue 2475 in the template, 2450 once the game takes decals away) faces are drawn in
    /// the prepass on every game version.
    ///
    /// Faces made by older versions are moved to that template once, in place (same asset id, same textures), when
    /// the structures are registered, before the game creates any batch for them.
    /// </summary>
    public static class FaceMaterials
    {
        private const string kAlphaCutoff = "_AlphaCutoffEnable";

        private static bool s_Resolved;
        private static int s_OpaqueHash = -1;
        private static int s_AlphaHash = -1;
        private static readonly HashSet<Colossal.Hash128> s_Checked = new HashSet<Colossal.Hash128>();

        /// <summary>The template hash for new faces, or -1 if the game has no alpha-test variant of the donor's template.</summary>
        public static int AlphaTemplateHash(SurfaceAsset donor)
        {
            Resolve(donor);
            return s_AlphaHash;
        }

        /// <summary>Faces moved to the alpha-test template this session.</summary>
        public static int Upgraded { get; private set; }

        /// <summary>
        /// Finds the alpha-test variant of the donor's template: the template HDRP's own validation of an alpha-tested
        /// copy matches (shader, render queue and keywords are what the game's material library keys templates by).
        /// </summary>
        private static void Resolve(SurfaceAsset donor)
        {
            if (s_Resolved) return;
            s_Resolved = true;
            donor.LoadProperties(useVT: false);
            s_OpaqueHash = donor.materialTemplateHash;
            var template = donor.GetTemplateMaterial();
            if (template == null)
            {
                Mod.log.Warn($"Sign faces: the donor surface has no template ({s_OpaqueHash})");
                return;
            }
            var library = AssetDatabase.global.resources.materialLibrary;
            var probe = new Material(template);
            try
            {
                probe.SetFloat(kAlphaCutoff, 1f);
                HDMaterial.ValidateMaterial(probe);
                s_AlphaHash = library.GetMaterialHash(probe);
                if (s_AlphaHash == -1)
                {
                    // Same shader and queue, and the template's keywords plus alpha test.
                    var wanted = new HashSet<string>(template.shaderKeywords) { "_ALPHATEST_ON" };
                    var match = library.m_Materials.FirstOrDefault(d => d.m_Material != null && d.m_Material.shader == template.shader
                        && d.m_Material.renderQueue == probe.renderQueue && wanted.SetEquals(d.m_Material.shaderKeywords));
                    if (match != null) s_AlphaHash = match.m_Hash;
                }
                var chosen = s_AlphaHash != -1 ? library.GetMaterial(s_AlphaHash) : null;
                var line = $"Sign faces: template {template.name} (queue {template.renderQueue}) -> " +
                    (chosen != null ? $"{chosen.name} (queue {chosen.renderQueue}, {s_AlphaHash})" : $"no alpha-test variant found (wanted queue {probe.renderQueue})");
                if (chosen != null) Mod.log.Info(line);
                else Mod.log.Warn(line);
            }
            finally
            {
                Object.Destroy(probe);
            }
        }

        /// <summary>
        /// Moves a face made by an older version (alpha-tested, on the donor's plain template) to the alpha-test
        /// template, rewriting its material file in place. Anything else is left alone. Returns whether it moved.
        /// </summary>
        public static bool Upgrade(SurfaceAsset surface, SurfaceAsset donor)
        {
            if (surface == null || !s_Checked.Add(surface.id.guid)) return false;
            Resolve(donor);
            if (s_AlphaHash == -1) return false;
            surface.LoadProperties(useVT: false);
            try
            {
                if (surface.materialTemplateHash != s_OpaqueHash) return false;
                if (surface.floats == null || !surface.floats.TryGetValue(kAlphaCutoff, out var cutoff) || cutoff < 0.5f) return false;
                surface.SetMaterialHash(s_AlphaHash);
                surface.SaveData();
                Upgraded++;
                return true;
            }
            finally
            {
                surface.UnloadProperties();
            }
        }
    }
}
