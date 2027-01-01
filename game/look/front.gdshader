shader_type spatial;
render_mode cull_disabled;
// Doors, shutters and painted boards, each one part of a sheet of pictures.
#include "res://look/air.gdshaderinc"
uniform sampler2D main_c : source_color, filter_linear_mipmap_anisotropic;
uniform sampler2D main_n : filter_linear_mipmap_anisotropic;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
varying vec3 world;
varying vec3 way;
void vertex() { world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; way = normalize(mat3(MODEL_MATRIX) * NORMAL); }
void fragment() {
	vec4 c = texture(main_c, UV), m = texture(main_n, UV);
	vec3 base = c.rgb * COLOR.rgb;
	float foot = world.z < -62.7 && world.y > 3.55 ? 3.6 : 0.0;
	vec4 close = texture(blend, vec2(world.x + world.z, world.y) / 1.9);
	base = mix(base, dust * 0.8, (1.0 - smoothstep(0.0, 0.2 + 0.8 * close.g, world.y - foot)) * 0.5 + 0.1 * close.r);
	vec3 right = normalize(cross(vec3(0, 1, 0), way));
	vec3 tilted = normalize(way + right * (m.r * 2.0 - 1.0) - vec3(0, 1, 0) * (m.g * 2.0 - 1.0));
	NORMAL = normalize((VIEW_MATRIX * vec4(FRONT_FACING ? tilted : -tilted, 0.0)).xyz);
	vec2 air = sky_at(world, FRONT_FACING ? way : -way);
	ALBEDO = base * mix(1.0, m.a, 0.6);
	AO = m.a * air.x;
	EMISSION = base * sun_bounce * air.y;
	ROUGHNESS = clamp(m.b + 0.05, 0.3, 1.0);
}
