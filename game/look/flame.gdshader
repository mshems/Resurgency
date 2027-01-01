shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
// A sheet of fire that always faces the viewer, torn by rising noise.
void vertex() {
	vec3 to = normalize(vec3(CAMERA_POSITION_WORLD.x - MODEL_MATRIX[3].x, 0.0, CAMERA_POSITION_WORLD.z - MODEL_MATRIX[3].z));
	vec3 right = cross(vec3(0, 1, 0), to);
	float size = length(MODEL_MATRIX[0].xyz);
	vec3 w = MODEL_MATRIX[3].xyz + (right * VERTEX.x + vec3(0, 1, 0) * VERTEX.y) * size;
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(w, 1.0);
	COLOR.a = fract(dot(MODEL_MATRIX[3].xyz, vec3(0.31, 0.7, 0.57)));
}
void fragment() {
	vec2 p = vec2(UV.x - 0.5, 1.0 - UV.y);
	float t = TIME * 0.9 + COLOR.a * 30.0;
	float n = texture(blend, vec2(p.x * 0.5 + COLOR.a * 3.0, p.y * 0.32 - t * 0.55)).r * 0.6 + texture(blend, vec2(p.x * 1.1, p.y * 0.7 - t * 1.05)).g * 0.4;
	p.x += (n - 0.5) * 0.35 * p.y;
	float body = 1.0 - smoothstep(0.0, 0.42 * (1.0 - p.y * 0.85), abs(p.x));
	float f = clamp(body * 1.35 + n * 1.25 - 0.85 - p.y * 0.85, 0.0, 1.0) * smoothstep(0.0, 0.08, p.y);
	ALBEDO = mix(vec3(1.0, 0.16, 0.02), vec3(1.0, 0.72, 0.3), smoothstep(0.1, 0.65, f)) * f * 5.0;
}
