shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, shadows_disabled, fog_disabled;
// The dot in an open sight. It is thrown onto the glass as if from far away, so it stays on the target wherever the eye is behind it.
uniform vec3 mark : source_color = vec3(1.0, 0.13, 0.06);
varying vec3 from;
varying vec3 at;

void vertex() {
	at = VERTEX;
	from = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

void fragment() {
	vec3 ray = at - from;
	vec2 mil = ray.xy / max(-ray.z, 1e-4) * 1000.0;
	float pixel = max(fwidth(mil.x), 1e-4), r = length(mil);
	float core = clamp((max(0.9, pixel * 1.25) - r) / pixel + 0.5, 0.0, 1.0);
	ALBEDO = mark * (core * 3.0 + exp(-r * r / 9.0) * 0.28);
}
