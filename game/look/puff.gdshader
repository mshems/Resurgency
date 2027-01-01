shader_type spatial;
render_mode unshaded, depth_draw_never, cull_disabled, shadows_disabled;
// Dust and smoke. One of four ragged puffs, which faces the viewer, melts into whatever it touches, and keeps out of rooms when it came from the street.
#include "res://look/air.gdshaderinc"
uniform sampler2D puffs : source_color, filter_linear_mipmap;
uniform sampler2D depths : hint_depth_texture, filter_nearest;
uniform vec3 tone : source_color = vec3(0.8, 0.7, 0.55);
uniform float soft = 1.0;
uniform float outdoors = 1.0;
varying vec3 world;
varying flat vec2 pick;
void vertex() {
	float a = INSTANCE_CUSTOM.x + 0.0;
	float size = length(MODEL_MATRIX[0].xyz);
	vec2 v = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * VERTEX.xy * size;
	world = MODEL_MATRIX[3].xyz;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz + vec3(v, 0.0);
	float n = floor(fract(INSTANCE_CUSTOM.z * 7.77 + float(INSTANCE_ID) * 0.37) * 4.0);
	pick = vec2(mod(n, 2.0), floor(n / 2.0)) * 0.5;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}
void fragment() {
	float a = texture(puffs, UV * 0.5 + pick).a;
	float raw = texture(depths, SCREEN_UV).r;
	vec4 back = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
	float gap = -back.z / back.w + VERTEX.z;
	a *= smoothstep(0.0, soft, gap) * smoothstep(0.4, 0.4 + soft * 2.0, -VERTEX.z);
	vec2 air = sky_at(world, vec3(0.0));
	a *= mix(1.0, smoothstep(0.25, 0.55, air.x), outdoors);
	ALBEDO = tone * COLOR.rgb * mix(0.75, 1.0, UV.y < 0.5 ? 1.0 : 0.6);
	ALPHA = a * COLOR.a;
}
