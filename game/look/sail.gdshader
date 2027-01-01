shader_type spatial;
render_mode cull_disabled;
// Cloth and leaves in the wind. Vertex alpha is how freely a point moves. Light comes through them.
#include "res://look/air.gdshaderinc"
uniform sampler2D weave_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D weave_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform bool leaf = false;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
varying vec3 world;
varying vec3 tint;
varying vec3 rest;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	rest = world;
	tint = UV.x > 1.5 ? INSTANCE_CUSTOM.rgb * COLOR.rgb : COLOR.rgb;
	float free = COLOR.a * wind.z, time = wind.w;
	float gust = textureLod(blend, world.xz / 41.0 - wind.xy * time * 0.11, 2.0).g * 1.7;
	float a = sin(time * (leaf ? 2.1 : 3.3) + world.x * 1.7 + world.z * 1.3), b = sin(time * (leaf ? 5.3 : 6.7) + world.x * 4.1 - world.z * 3.3 + world.y * 2.0);
	vec3 push = vec3(wind.x, leaf ? -0.25 : 0.12 * a, wind.y) * free * gust * (0.24 + 0.1 * a) + NORMAL * b * free * gust * (leaf ? 0.02 : 0.045);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(world + mat3(MODEL_MATRIX) * NORMAL * 0.0 + push, 1.0)).xyz;
	world += push;
}

void fragment() {
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz), a = abs(n);
	vec2 uv = a.y > max(a.x, a.z) ? rest.xz : (a.x > a.z ? rest.zy : rest.xy);
	vec3 base = tint;
	float shade = 1.0;
	vec4 patches = texture(blend, uv / 3.1);
	if (!leaf) {
		vec4 c = texture(weave_c, uv / 0.5), m = texture(weave_n, uv / 0.5);
		base *= c.rgb / textureLod(weave_c, vec2(0.5), 10.0).rgb;
		shade = m.a;
		base = mix(base, vec3(dot(base, vec3(0.34))) * 1.15, 0.25 * patches.g);
		NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4((m.r - 0.5) * 0.5, (m.g - 0.5) * 0.5, 0.0, 0.0)).xyz);
	}
	base = mix(base, dust, (leaf ? 0.3 : 0.18) * patches.r * smoothstep(-0.2, 0.7, abs(n.y)));
	if (!FRONT_FACING) n = -n;
	vec2 air = sky_at(world, vec3(0, 0.4, 0));
	ALBEDO = base;
	BACKLIGHT = base * (leaf ? 0.55 : 0.6);
	AO = shade * air.x;
	EMISSION = base * sun_bounce * air.y;
	ROUGHNESS = leaf ? 0.62 : 0.95;
	SPECULAR = leaf ? 0.3 : 0.1;
}
