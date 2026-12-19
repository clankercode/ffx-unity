// Lane B563: ClassicMap's TargetMask / TargetId program, one include for every shader that replaces
// ClassicMap on map geometry. The including pass defines FFXU_TARGET_MASK or FFXU_TARGET_ID. Not four copies
// of the pass: ShaderLab does not expand an #include of Pass blocks, so each shader keeps the pass states
// (the same Cull / ZTest / ZWrite ClassicMap uses) and this file is the program.
#pragma vertex Vert
#pragma fragment Frag
#pragma target 3.5
#pragma multi_compile_local _ FFX_ALPHA_TEST
#pragma multi_compile_local _ FFX_UV_ANIM
#pragma multi_compile_local _ FFX_UV1
#pragma multi_compile_local _ FFX_UV_MORPH
#pragma multi_compile_local _ FFX_UV_SCROLL
#define FFX_MAP 1
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
