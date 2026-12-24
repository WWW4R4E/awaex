using System;
using System.Collections.Generic;

namespace awaex.Settings;

/// <summary>
/// Curated open-source base16 color schemes from tinted-theming/schemes (MIT):
/// https://github.com/tinted-theming/schemes/tree/spec-0.11/base16
/// Each entry stores the exact base00..base0F hex values plus the base16 slot used as
/// the UI accent (base08..base0F). ThemePalette derives both the preview cards and the
/// applied CSS variables from this single source.
/// </summary>
public sealed record Base16Scheme(
	string Id,
	string Name,
	bool IsDark,
	int AccentIndex,
	string Base00, string Base01, string Base02, string Base03,
	string Base04, string Base05, string Base06, string Base07,
	string Base08, string Base09, string Base0A, string Base0B,
	string Base0C, string Base0D, string Base0E, string Base0F)
{
	public IReadOnlyList<string> Colors =>
	[
		Base00, Base01, Base02, Base03, Base04, Base05, Base06, Base07,
		Base08, Base09, Base0A, Base0B, Base0C, Base0D, Base0E, Base0F,
	];

	/// <summary>base08..base0D terminal/UI swatch colors.</summary>
	public IReadOnlyList<string> Swatches => [Base08, Base09, Base0A, Base0B, Base0C, Base0D];

	public string Primary => Colors[AccentIndex];
}

public static class Base16Schemes
{
	public static IReadOnlyList<Base16Scheme> All { get; } =
	[
		new("default-dark", "Default Dark", true, 13, "#181818", "#282828", "#383838", "#585858", "#B8B8B8", "#D8D8D8", "#E8E8E8", "#F8F8F8", "#AB4642", "#DC9656", "#F7CA88", "#A1B56C", "#86C1B9", "#7CAFC2", "#BA8BAF", "#A16946"),
		new("catppuccin-mocha", "Catppuccin Mocha", true, 14, "#1E1E2E", "#181825", "#313244", "#45475A", "#585B70", "#CDD6F4", "#F5E0DC", "#B4BEFE", "#F38BA8", "#FAB387", "#F9E2AF", "#A6E3A1", "#94E2D5", "#89B4FA", "#CBA6F7", "#F2CDCD"),
		new("catppuccin-macchiato", "Catppuccin Macchiato", true, 14, "#24273A", "#1E2030", "#363A4F", "#494D64", "#5B6078", "#CAD3F5", "#F4DBD6", "#B7BDF8", "#ED8796", "#F5A97F", "#EED49F", "#A6DA95", "#8BD5CA", "#8AADF4", "#C6A0F6", "#F0C6C6"),
		new("catppuccin-frappe", "Catppuccin Frappe", true, 14, "#303446", "#292C3C", "#414559", "#51576D", "#626880", "#C6D0F5", "#F2D5CF", "#BABBF1", "#E78284", "#EF9F76", "#E5C890", "#A6D189", "#81C8BE", "#8CAAEE", "#CA9EE6", "#EEBEBE"),
		new("tokyo-night-dark", "Tokyo Night Dark", true, 13, "#1A1B26", "#16161E", "#2F3549", "#444B6A", "#787C99", "#A9B1D6", "#CBCCD1", "#D5D6DB", "#C0CAF5", "#A9B1D6", "#0DB9D7", "#9ECE6A", "#B4F9F8", "#2AC3DE", "#BB9AF7", "#F7768E"),
		new("tokyo-night-storm", "Tokyo Night Storm", true, 13, "#24283B", "#16161E", "#343A52", "#444B6A", "#787C99", "#A9B1D6", "#CBCCD1", "#D5D6DB", "#C0CAF5", "#A9B1D6", "#0DB9D7", "#9ECE6A", "#B4F9F8", "#2AC3DE", "#BB9AF7", "#F7768E"),
		new("nord", "Nord", true, 12, "#2E3440", "#3B4252", "#434C5E", "#4C566A", "#D8DEE9", "#E5E9F0", "#ECEFF4", "#8FBCBB", "#BF616A", "#D08770", "#EBCB8B", "#A3BE8C", "#88C0D0", "#81A1C1", "#B48EAD", "#5E81AC"),
		new("dracula", "Dracula", true, 13, "#282A36", "#21222C", "#44475A", "#6272A4", "#9EA8C7", "#F8F8F2", "#F8F8F2", "#FFFFFF", "#FF5555", "#FFB86C", "#F1FA8C", "#50FA7B", "#8BE9FD", "#BD93F9", "#FF79C6", "#993333"),
		new("gruvbox-dark", "Gruvbox dark", true, 10, "#282828", "#3C3836", "#504945", "#665C54", "#928374", "#EBDBB2", "#FBF1C7", "#F9F5D7", "#CC241D", "#D65D0E", "#D79921", "#98971A", "#689D6A", "#458588", "#B16286", "#9D0006"),
		new("solarized-dark", "Solarized Dark", true, 10, "#002B36", "#073642", "#586E75", "#657B83", "#839496", "#93A1A1", "#EEE8D5", "#FDF6E3", "#DC322F", "#CB4B16", "#B58900", "#859900", "#2AA198", "#268BD2", "#6C71C4", "#D33682"),
		new("rose-pine", "Rosé Pine", true, 13, "#191724", "#1F1D2E", "#26233A", "#6E6A86", "#908CAA", "#E0DEF4", "#E0DEF4", "#524F67", "#EB6F92", "#F6C177", "#EBBCBA", "#31748F", "#9CCFD8", "#C4A7E7", "#F6C177", "#524F67"),
		new("rose-pine-moon", "Rosé Pine Moon", true, 13, "#232136", "#2A273F", "#393552", "#6E6A86", "#908CAA", "#E0DEF4", "#E0DEF4", "#56526E", "#EB6F92", "#F6C177", "#EA9A97", "#3E8FB0", "#9CCFD8", "#C4A7E7", "#F6C177", "#56526E"),
		new("everforest-dark-medium", "Everforest Dark Medium", true, 12, "#2D353B", "#343F44", "#3D484D", "#475258", "#7A8478", "#859289", "#9DA9A0", "#D3C6AA", "#E67E80", "#E69875", "#DBBC7F", "#A7C080", "#83C092", "#7FBBB3", "#D699B6", "#514045"),
		new("kanagawa", "Kanagawa", true, 13, "#1F1F28", "#16161D", "#223249", "#54546D", "#727169", "#DCD7BA", "#C8C093", "#717C7C", "#C34043", "#FFA066", "#C0A36E", "#76946A", "#6A9589", "#7E9CD8", "#957FB8", "#D27E99"),
		new("onedark", "OneDark", true, 13, "#282C34", "#353B45", "#3E4451", "#545862", "#565C64", "#ABB2BF", "#B6BDCA", "#C8CCD4", "#E06C75", "#D19A66", "#E5C07B", "#98C379", "#56B6C2", "#61AFEF", "#C678DD", "#BE5046"),
		new("material-palenight", "Material Palenight", true, 14, "#292D3E", "#444267", "#32374D", "#676E95", "#8796B0", "#959DCB", "#959DCB", "#FFFFFF", "#F07178", "#F78C6C", "#FFCB6B", "#C3E88D", "#89DDFF", "#82AAFF", "#C792EA", "#FF5370"),
		new("github-dark", "Github Dark", true, 13, "#0D1117", "#151B23", "#2F3742", "#656C76", "#9198A1", "#D1D7E0", "#F0F6FC", "#FFFFFF", "#FF7B72", "#FFA657", "#D29922", "#3FB950", "#39C5CF", "#58A6FF", "#BE8FFF", "#FFA198"),
		new("monokai", "Monokai", true, 14, "#272822", "#383830", "#49483E", "#75715E", "#A59F85", "#F8F8F2", "#F5F4F1", "#F9F8F5", "#F92672", "#FD971F", "#F4BF75", "#A6E22E", "#A1EFE4", "#66D9EF", "#AE81FF", "#CC6633"),
		new("ayu-dark", "Ayu Dark", true, 13, "#0B0E14", "#131721", "#202229", "#3E4B59", "#BFBDB6", "#E6E1CF", "#ECE8DB", "#F2F0E7", "#F07178", "#FF8F40", "#FFB454", "#AAD94C", "#95E6CB", "#59C2FF", "#D2A6FF", "#E6B450"),
		new("oxocarbon-dark", "Oxocarbon Dark", true, 12, "#161616", "#262626", "#393939", "#525252", "#DDE1E6", "#F2F4F8", "#FFFFFF", "#08BDBA", "#EE5396", "#FF7EB6", "#FF6F00", "#42BE65", "#3DDBD9", "#33B1FF", "#BE95FF", "#82CFFF"),
		new("zenburn", "Zenburn", true, 12, "#383838", "#404040", "#606060", "#6F6F6F", "#808080", "#DCDCCC", "#C0C0C0", "#FFFFFF", "#DCA3A3", "#DFAF8F", "#E0CF9F", "#5F7F5F", "#93E0E3", "#7CB8BB", "#DC8CC3", "#000000"),
		new("tomorrow-night", "Tomorrow Night", true, 13, "#1D1F21", "#282A2E", "#373B41", "#969896", "#B4B7B4", "#C5C8C6", "#E0E0E0", "#FFFFFF", "#CC6666", "#DE935F", "#F0C674", "#B5BD68", "#8ABEB7", "#81A2BE", "#B294BB", "#A3685A"),
		new("chicago-night", "Chicago Night", true, 14, "#1E2A24", "#2A3B32", "#364C40", "#5F7368", "#8A9A91", "#A7B8AF", "#C1CDC7", "#DBE3DE", "#C60C30", "#F9461C", "#F9E300", "#009B3A", "#00A1DE", "#522398", "#E27EA6", "#62361B"),
		new("flexoki-dark", "Flexoki Dark", true, 13, "#100F0F", "#1C1B1A", "#282726", "#575653", "#878580", "#CECDC3", "#E6E4D9", "#FFFCF0", "#D14D41", "#DA702C", "#D0A215", "#879A39", "#3AA99F", "#4385BE", "#8B7EC8", "#CE5D97"),
		new("deep-oceanic-next", "Deep Oceanic Next", true, 12, "#001C1F", "#002931", "#003640", "#004852", "#0093A3", "#D4E1E8", "#E0E9EF", "#F2F7F9", "#D3464D", "#E37552", "#F3B863", "#63B784", "#4FB7AE", "#568CCF", "#8B66D6", "#D0658E"),
		new("default-light", "Default Light", false, 13, "#F8F8F8", "#E8E8E8", "#D8D8D8", "#B8B8B8", "#585858", "#383838", "#282828", "#181818", "#AB4642", "#DC9656", "#F7CA88", "#A1B56C", "#86C1B9", "#7CAFC2", "#BA8BAF", "#A16946"),
		new("catppuccin-latte", "Catppuccin Latte", false, 14, "#EFF1F5", "#E6E9EF", "#CCD0DA", "#BCC0CC", "#ACB0BE", "#4C4F69", "#DC8A78", "#7287FD", "#D20F39", "#FE640B", "#DF8E1D", "#40A02B", "#179299", "#1E66F5", "#8839EF", "#DD7878"),
		new("tokyo-night-light", "Tokyo Night Light", false, 13, "#D5D6DB", "#CBCCD1", "#DFE0E5", "#9699A3", "#4C505E", "#343B59", "#1A1B26", "#1A1B26", "#343B58", "#965027", "#166775", "#485E30", "#3E6968", "#34548A", "#5A4A78", "#8C4351"),
		new("nord-light", "Nord Light", false, 13, "#E5E9F0", "#C2D0E7", "#B8C5DB", "#AEBACF", "#60728C", "#2E3440", "#3B4252", "#29838D", "#99324B", "#AC4426", "#9A7500", "#4F894C", "#398EAC", "#3B6EA8", "#97365B", "#5272AF"),
		new("gruvbox-light", "Gruvbox Light", false, 10, "#FBF1C7", "#EBDBB2", "#D5C4A1", "#BDAE93", "#7C6F64", "#3C3836", "#282828", "#1D2021", "#CC241D", "#D65D0E", "#D79921", "#98971A", "#689D6A", "#458588", "#B16286", "#9D0006"),
		new("solarized-light", "Solarized Light", false, 10, "#FDF6E3", "#EEE8D5", "#93A1A1", "#839496", "#657B83", "#586E75", "#073642", "#002B36", "#DC322F", "#CB4B16", "#B58900", "#859900", "#2AA198", "#268BD2", "#6C71C4", "#D33682"),
		new("rose-pine-dawn", "Rosé Pine Dawn", false, 13, "#FAF4ED", "#FFFAF3", "#F2E9DE", "#9893A5", "#797593", "#575279", "#575279", "#CECACD", "#B4637A", "#EA9D34", "#D7827E", "#286983", "#56949F", "#907AA9", "#EA9D34", "#CECACD"),
		new("everforest-light-medium", "Everforest Light (Medium)", false, 12, "#FDF6E3", "#F4F0D9", "#E6E2CC", "#939F91", "#829181", "#5C6A72", "#475258", "#2D353B", "#F85552", "#F57D26", "#DFA000", "#8DA101", "#35A77C", "#3A94C5", "#DF69BA", "#829181"),
		new("one-light", "One Light", false, 13, "#FAFAFA", "#F0F0F1", "#E5E5E6", "#A0A1A7", "#696C77", "#383A42", "#202227", "#090A0B", "#CA1243", "#D75F00", "#C18401", "#50A14F", "#0184BC", "#4078F2", "#A626A4", "#986801"),
		new("github", "Github", false, 13, "#FFFFFF", "#F6F8FA", "#D1D9E0", "#818B98", "#59636E", "#454C54", "#25292E", "#1F2328", "#CF222E", "#953800", "#9A6700", "#116329", "#1B7C83", "#0969DA", "#8250DF", "#A40E26"),
		new("ayu-light", "Ayu Light", false, 13, "#F8F9FA", "#EDEFF1", "#D2D4D8", "#A0A6AC", "#8A9199", "#5C6166", "#4E5257", "#404447", "#F07171", "#FA8D3E", "#F2AE49", "#6CBF49", "#4CBF99", "#399EE6", "#A37ACC", "#E6BA7E"),
		new("tomorrow", "Tomorrow", false, 13, "#FFFFFF", "#E0E0E0", "#C5C8C6", "#B4B7B4", "#969896", "#373B41", "#282A2E", "#1D1F21", "#C82829", "#F5871F", "#EAB700", "#718C00", "#3E999F", "#4271AE", "#8959A8", "#A3685A"),
		new("papercolor-light", "PaperColor Light", false, 13, "#EEEEEE", "#C4C4C4", "#9E9E9E", "#858585", "#6B6B6B", "#5E5E5E", "#525252", "#444444", "#D70000", "#D75F00", "#D75F00", "#008700", "#0087AF", "#005F87", "#8700AF", "#AF0000"),
		new("oxocarbon-light", "Oxocarbon Light", false, 13, "#F2F4F8", "#DDE1E6", "#BEC6CF", "#A1ACBA", "#68788D", "#525F70", "#3D4652", "#272D35", "#FF7EB6", "#EE5396", "#FF6F00", "#42BE65", "#673AB7", "#0F62FE", "#BE95FF", "#803800"),
		new("flexoki-light", "Flexoki Light", false, 13, "#FFFCF0", "#F2F0E5", "#E6E4D9", "#CECDC3", "#9F9D96", "#403E3C", "#282726", "#100F0F", "#AF3029", "#BC5215", "#AD8301", "#66800B", "#24837B", "#205EA6", "#5E409D", "#A02F6F"),
		new("chicago-day", "Chicago Day", false, 14, "#E8F0EA", "#D1E0D7", "#B9D0C3", "#8A9A91", "#4B5A51", "#364C40", "#2A3B32", "#1E2A24", "#C60C30", "#F9461C", "#968400", "#009B3A", "#00A1DE", "#522398", "#E27EA6", "#62361B"),
		new("atelier-dune-light", "Atelier Dune Light", false, 13, "#FEFBEC", "#E8E4CF", "#A6A28C", "#999580", "#7D7A68", "#6E6B5E", "#292824", "#20201D", "#D73737", "#B65611", "#AE9513", "#60AC39", "#1FAD83", "#6684E1", "#B854D4", "#D43552"),
		new("sagelight", "Sagelight", false, 13, "#F8F8F8", "#E8E8E8", "#D8D8D8", "#B8B8B8", "#585858", "#383838", "#282828", "#181818", "#FA8480", "#FFAA61", "#FFDC61", "#A0D2C8", "#A2D6F5", "#A0A7D2", "#C8A0D2", "#D2B2A0"),
		new("cupcake", "Cupcake", false, 13, "#FBF1F2", "#F2F1F4", "#D8D5DD", "#BFB9C6", "#A59DAF", "#8B8198", "#72677E", "#585062", "#D57E85", "#EBB790", "#DCB16C", "#A3B367", "#69A9A7", "#7297B9", "#BB99B4", "#BAA58C"),
		new("google-light", "Google Light", false, 13, "#FFFFFF", "#E0E0E0", "#C5C8C6", "#B4B7B4", "#969896", "#373B41", "#282A2E", "#1D1F21", "#CC342B", "#F96A38", "#FBA922", "#198844", "#3971ED", "#3971ED", "#A36AC7", "#3971ED"),
	];
}
