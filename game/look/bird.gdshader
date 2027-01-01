shader_type spatial;
render_mode cull_disabled, unshaded;
// A flock on the wing. Each bird rides its own circle, and beats its wings now and then.
uniform vec3 tone : source_color = vec3(0.12);
void vertex() {
	float luck = INSTANCE_CUSTOM.x, t = TIME * (0.16 + 0.03 * luck) + luck * 1.1;
	float r = 16.0 + 9.0 * INSTANCE_CUSTOM.y + 4.0 * sin(t * 0.7 + luck * 9.0);
	vec3 at = vec3(cos(t) * r, INSTANCE_CUSTOM.z * 5.0 + 2.0 * sin(t * 1.3 + luck * 20.0), sin(t) * r);
	float beat = sin(TIME * 9.0 + luck * 40.0) * smoothstep(-0.2, 0.5, sin(TIME * 0.8 + luck * 30.0));
	vec3 v = VERTEX;
	v.y += abs(v.x) * (0.18 + 0.75 * beat);
	float yaw = -t;
	VERTEX = vec3(cos(yaw) * v.x + sin(yaw) * v.z, v.y + v.x * 0.35, -sin(yaw) * v.x + cos(yaw) * v.z) + at;
}
void fragment() { ALBEDO = tone; }
