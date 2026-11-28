using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Атмосферный туман поверх непрозрачной сцены (до прозрачных): полноэкранный треугольник с шейдером
    /// Hidden/ColorsAction/AtmosphereFog восстанавливает позицию пикселя из глубины и смешивает его с цветом тумана.
    /// Прозрачные (вода, частицы, следы) добавляют тот же туман в своих шейдерах. Параметры — пресет атмосферы
    /// (<see cref="Atmosphere"/>); без него и для камер превью проход не добавляется.
    /// </summary>
    public sealed class AtmosphereFogFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader shader;
        [SerializeField] private RenderPassEvent passEvent = RenderPassEvent.BeforeRenderingTransparents;

        private Material material;
        private FogPass pass;

        public override void Create()
        {
            if (shader == null)
                shader = Shader.Find("Hidden/ColorsAction/AtmosphereFog");
            pass = new FogPass { renderPassEvent = passEvent };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var cam = renderingData.cameraData.camera;
            if (shader == null || !Atmosphere.FogEnabledFor(cam))
                return;
            if (material == null)
                material = CoreUtils.CreateEngineMaterial(shader);
            pass.Setup(material);
            pass.ConfigureInput(ScriptableRenderPassInput.Depth);
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            material = null;
        }

        private sealed class FogPass : ScriptableRenderPass
        {
            private Material material;

            public FogPass()
            {
                profilingSampler = new ProfilingSampler("Atmosphere Fog");
                requiresIntermediateTexture = true;
            }

            public void Setup(Material mat) => material = mat;

            private sealed class PassData
            {
                public Material Material;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer || !resources.cameraDepthTexture.IsValid())
                    return;

                using var builder = renderGraph.AddRasterRenderPass<PassData>("Atmosphere Fog", out var data, profilingSampler);
                data.Material = material;
                builder.UseTexture(resources.cameraDepthTexture);
                // ReadWrite: туман смешивается с уже нарисованной сценой (альфа-блендинг), содержимое нужно сохранить.
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3));
            }
        }
    }
}
