shader_type spatial;
render_mode cull_disabled;
#include "res://look/air.gdshaderinc"
// One shader for every surface. Textures are laid on by position, so boxes of any size need no unwrapping.
// Vertex color is the tint (its alpha is wear, 0 to 1); UV.x = 1 turns the texture on its side; UV.y shifts it.
uniform sampler2D main_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D main_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D under_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D under_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform float tile = 2.0;
uniform float under_tile = 1.6;
uniform bool worn = false;          // shows the under surface where the wear is
uniform bool local = false;         // for things that move
uniform bool boned = false;         // for people: CUSTOM0 and CUSTOM1 hold the point and its normal at rest
uniform bool dyed = false;          // color comes from the tint alone, the texture only varies it
uniform float detail = 1.0;         // 0 is flat color, 1 the full texture
uniform float relief = 1.0;
uniform float grime = 0.5;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
uniform float shine = 0.0;          // makes the surface smoother than its texture says
uniform float metal = 0.0;
varying vec3 place;
varying vec3 facing;
varying vec3 tinted;
varying mat3 spin;                  // from where the texture was laid on to the world

void vertex() {
	tinted = UV.x > 1.5 ? COLOR.rgb * INSTANCE_CUSTOM.rgb : COLOR.rgb;
	place = local ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	facing = local ? NORMAL : normalize(mat3(MODEL_MATRIX) * NORMAL);
	spin = local ? mat3(MODEL_MATRIX) : mat3(1.0);
	if (boned) {
		place = CUSTOM0.xyz;
		facing = normalize(CUSTOM1.xyz);
		vec3 t0 = normalize(cross(facing, abs(facing.y) < 0.9 ? vec3(0, 1, 0) : vec3(1, 0, 0)));
		vec3 n1 = normalize(NORMAL), t1 = normalize(TANGENT);
		spin = mat3(MODEL_MATRIX) * mat3(t1, cross(n1, t1), n1) * transpose(mat3(t0, cross(facing, t0), facing));
	}
}

void fragment() {
	vec3 n = normalize(facing), a = abs(n), t, b;
	vec2 uv;
	if (a.y > a.x && a.y > a.z) { uv = place.xz; t = vec3(1, 0, 0); b = vec3(0, 0, 1); }
	else if (a.x > a.z) { uv = vec2(place.z, -place.y); t = vec3(0, 0, 1); b = vec3(0, -1, 0); }
	else { uv = vec2(place.x, -place.y); t = vec3(1, 0, 0); b = vec3(0, -1, 0); }
	vec2 flat_uv = uv;
	if (mod(UV.x + 0.25, 2.0) > 0.75) { uv = uv.yx; vec3 s = t; t = b; b = s; }
	uv += UV.y * vec2(3.7, 7.3);
	vec4 c = texture(main_c, uv / tile), m = texture(main_n, uv / tile);
	vec3 average = textureLod(main_c, vec2(0.5), 10.0).rgb;
	vec3 base = dyed ? tinted * mix(vec3(1.0), c.rgb / average, detail) : mix(average, c.rgb, detail) * tinted;
	vec4 patches = texture(blend, flat_uv / 7.0), close = texture(blend, flat_uv / 2.3 + 0.37);
	float rough = m.b, shade = mix(1.0, m.a, detail);
	vec2 tilt = (m.rg * 2.0 - 1.0) * relief;
	if (worn) {
		float at = patches.r * 0.75 + close.g * 0.25, edge = 1.0 - COLOR.a * 0.75;
		float gone = smoothstep(edge, edge + 0.012, at) * step(0.02, detail);
		vec4 uc = texture(under_c, flat_uv / under_tile), um = texture(under_n, flat_uv / under_tile);
		base = mix(base, uc.rgb, gone);
		// A dark lip just inside the broken edge gives it thickness.
		base *= 1.0 - 0.45 * gone * (1.0 - smoothstep(edge + 0.012, edge + 0.035, at));
		rough = mix(rough, um.b, gone);
		shade *= mix(1.0, um.a, gone);
		tilt = mix(tilt, (um.rg * 2.0 - 1.0) * relief, gone);
	}
	if (!local) {
		float side = 1.0 - smoothstep(0.35, 0.75, n.y);
		float low = side * (1.0 - smoothstep(0.0, 0.35 + 0.9 * close.g * detail, place.y));
		float streaks = side * smoothstep(0.55, 0.85, patches.a) * 0.35 * detail;
		base = mix(base, dust * (0.7 + 0.5 * close.g * detail), low * grime);
		base *= 1.0 - streaks * grime;
		base = mix(base, dust, (1.0 - side) * grime * 0.45 * mix(0.6, smoothstep(0.3, 0.7, close.r) * step(0.1, place.y), detail));
	}
	vec3 world = normalize(n + (t * tilt.x + b * tilt.y) * detail);
	if (!FRONT_FACING) world = -world;
	NORMAL = normalize((VIEW_MATRIX * vec4(spin * world, 0.0)).xyz);
	ALBEDO = base * mix(1.0, shade, 0.5);
	vec2 air = sky_at((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, normalize(spin * n));
	AO = shade * air.x;
	EMISSION = base * sun_bounce * air.y;
	ROUGHNESS = clamp(rough - shine, 0.08, 1.0);
	METALLIC = metal;
	SPECULAR = 0.4;
}
