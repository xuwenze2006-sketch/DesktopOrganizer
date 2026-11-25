(() => {
  "use strict";

  const studio = window.StudyPet3D || (window.StudyPet3D = {});

  studio.loadAvatar = async function loadAvatar(THREE) {
    const { GLTFLoader, VRMLoaderPlugin } = window.StudyPetVRMRuntime;
    const packed = atob(studio.avatarGzip);
    const bytes = new Uint8Array(packed.length);
    for (let i = 0; i < packed.length; i++) bytes[i] = packed.charCodeAt(i);
    const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip"));
    const model = await new Response(stream).arrayBuffer();

    // All images and buffers are embedded in the GLB. This also works on file://.
    const manager = new THREE.LoadingManager();
    manager.setURLModifier((url) => {
      if (url.startsWith("blob:") || url.startsWith("data:")) return url;
      throw new Error("人物模型包含外部资源。");
    });
    const loader = new GLTFLoader(manager);
    loader.register((parser) => new VRMLoaderPlugin(parser));
    const gltf = await loader.parseAsync(model, "");
    const avatar = gltf.userData.vrm;
    if (!avatar?.humanoid) throw new Error("无法读取人物骨架。");
    return avatar;
  };
})();
