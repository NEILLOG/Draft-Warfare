shader_type canvas_item;

// L0 Procedural Warm Off-White Grid Paper Background (#F7F3E8, 50px grid)
uniform vec4 paper_color : source_color = vec4(0.9686, 0.9529, 0.9098, 1.0);
uniform vec4 minor_grid_color : source_color = vec4(0.49, 0.62, 0.75, 0.20);
uniform vec4 major_grid_color : source_color = vec4(0.38, 0.53, 0.68, 0.30);
uniform vec2 canvas_size = vec2(1920.0, 1080.0);
uniform float grid_size = 50.0;
uniform float major_every = 5.0;
uniform float line_width = 1.0;
uniform float paper_grain_strength = 0.022;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

void fragment() {
    vec2 px = UV * canvas_size;

    // Subtle warm paper grain
    float grain = (hash21(floor(px * 0.5)) - 0.5) * paper_grain_strength;
    vec3 col = paper_color.rgb + vec3(grain, grain * 0.9, grain * 0.7);

    // Subtle soft paper vignette around page edges
    vec2 center_dist = (UV - vec2(0.5)) * 2.0;
    float edge_fade = dot(center_dist, center_dist);
    col *= (1.0 - edge_fade * 0.032);

    // 50px minor grid lines
    vec2 minor_mod = mod(px, grid_size);
    float minor_x = step(minor_mod.x, line_width) + step(grid_size - line_width * 0.5, minor_mod.x);
    float minor_y = step(minor_mod.y, line_width) + step(grid_size - line_width * 0.5, minor_mod.y);
    float minor_line = clamp(minor_x + minor_y, 0.0, 1.0);

    // 250px major grid lines
    float major_size = grid_size * major_every;
    vec2 major_mod = mod(px, major_size);
    float major_x = step(major_mod.x, line_width * 1.4);
    float major_y = step(major_mod.y, line_width * 1.4);
    float major_line = clamp(major_x + major_y, 0.0, 1.0);

    col = mix(col, minor_grid_color.rgb, minor_line * minor_grid_color.a);
    col = mix(col, major_grid_color.rgb, major_line * major_grid_color.a);

    COLOR = vec4(col, 1.0);
}
