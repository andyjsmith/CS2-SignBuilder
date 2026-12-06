using System.Collections.Generic;
using System.Linq;
using Colossal.IO.AssetDatabase;
using SignBuilder.Assemblies;
using SignBuilder.Core;
using UnityEngine;

namespace SignBuilder.Tests
{
    internal sealed partial class SpikeRunner
    {
        /// <summary>
        /// Every run (at the end): how the game draws sign faces. For each kind of batch material the game made (faces,
        /// steel, and the game's own alpha-tested materials for reference): render queue, GBuffer depth test and alpha
        /// test. A face draws only in the depth prepass queues (2450-2500 always, 2225+ with decals).
        /// </summary>
        private static void FaceProbe()
        {
            try
            {
                SpikeReport.Set("faces.upgraded", FaceMaterials.Upgraded);
                var donor = SignBuilderRuntime.Donor(new Assemblies.RuntimePrefabs());
                SpikeReport.Set("faces.alphaTemplate", FaceMaterials.AlphaTemplateHash(donor));
                var template = donor.GetTemplateMaterial();
                var library = AssetDatabase.global.resources.materialLibrary;
                var i = 0;
                foreach (var d in library.m_Materials.Where(d => d.m_Material != null && template != null && d.m_Material.shader == template.shader))
                {
                    SpikeReport.Set($"faces.library.{i++}", $"{d.m_Material.name} hash={d.m_Hash} queue={d.m_Material.renderQueue} noDecal={(d.m_NoDecalMaterial != null ? d.m_NoDecalMaterial.renderQueue.ToString() : "-")} " +
                        $"keywords={string.Join(",", d.m_Material.shaderKeywords.OrderBy(k => k))}");
                }
                var batches = Resources.FindObjectsOfTypeAll<Material>().Where(m => m.name.StartsWith("Batch (")).ToList();
                string Kind(Material m) => m.name.StartsWith("Batch (SignBuilder_Face") ? "face" : m.name.StartsWith("Batch (SignBuilder_Steel") ? "steel"
                    : m.IsKeywordEnabled("_ALPHATEST_ON") ? "vanillaAlphaTest" : null;
                foreach (var g in batches.Select(m => (kind: Kind(m), m)).Where(x => x.kind != null)
                             .GroupBy(x => $"{x.kind}.queue{x.m.renderQueue}.ztest{(x.m.HasProperty("_ZTestGBuffer") ? x.m.GetInt("_ZTestGBuffer") : -1)}.alpha{x.m.IsKeywordEnabled("_ALPHATEST_ON")}"))
                {
                    SpikeReport.Set($"faces.batch.{g.Key}", g.Count());
                }
                var faces = batches.Where(m => Kind(m) == "face").ToList();
                SpikeReport.Set("faces.batchCount", faces.Count);
                SpikeReport.Set("faces.inPrepass", faces.Count(m => m.renderQueue >= 2450 && m.renderQueue <= 2500));
            }
            catch (System.Exception e)
            {
                SpikeReport.Set("faces.error", e.ToString());
            }
        }
    }
}
