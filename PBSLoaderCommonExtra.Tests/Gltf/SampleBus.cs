namespace PBSLoaderCommonExtra.Tests.Gltf;

internal static class SampleBus
{
    /// <summary>
    /// Ônibus na convenção do glTF exportado pelo Blender: frente em +Z, e, olhando para a frente com Y para cima, a
    /// esquerda do motorista fica em +X. Os nomes batem com <see cref="Manifest.PackageFolder.ValidManifest"/>.
    /// </summary>
    public static TestGlb Glb()
    {
        var glb = new TestGlb();
        int body = glb.Node("Carroceria", new[] { 0f, 1.5f, 0.7f }, withMesh: true);
        glb.Node("Roda.DE", new[] { 0.95f, 0.52f, 3.7f });
        glb.Node("Roda.DD", new[] { -0.95f, 0.52f, 3.7f });
        glb.Node("Roda.TE", new[] { 0.95f, 0.52f, -2.3f });
        glb.Node("Roda.TD", new[] { -0.95f, 0.52f, -2.3f });
        glb.Node("Volante", new[] { 0.7f, 1.5f, 5.6f });
        glb.Node("Porta1.A", new[] { -1.27f, 1.6f, 5.35f });
        glb.Node("Porta1.B", new[] { -1.27f, 1.6f, 4.85f });
        glb.Node("Porta2", new[] { -1.27f, 1.6f, -0.5f });
        glb.Node("Banco.001", new[] { 0.6f, 0.9f, 2f }, parent: body);
        glb.Node("Banco.002", new[] { -0.6f, 0.9f, 2f }, parent: body);
        return glb;
    }
}
