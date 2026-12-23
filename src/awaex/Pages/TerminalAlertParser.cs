using System;
using System.Collections.Generic;
using System.Text;

namespace awaex.Pages;

/// <summary>
/// Pure detector for terminal bell (BEL) and terminal-originated notifications
/// (OSC 9 ; text BEL/ST and OSC 777 ; notify ; title ; body BEL/ST) inside a VT chunk.
/// Sequences split across chunks are ignored; VT bytes are never consumed or changed.
/// </summary>
public static class TerminalAlertParser
{
	public sealed record Alerts(bool Bell, IReadOnlyList<(string Title, string Body)> Notifications);

	static readonly Alerts None = new(false, Array.Empty<(string, string)>());

	public static Alerts Scan(byte[]? data)
	{
		if (data is null || data.Length == 0) return None;
		bool bell = false;
		List<(string, string)>? notes = null;

		for (int i = 0; i < data.Length; i++)
		{
			if (data[i] == 0x07)
			{
				bell = true;
				continue;
			}
			if (data[i] != 0x1B || i + 2 >= data.Length || data[i + 1] != (byte)']') continue;

			int idStart = i + 2;
			int semi = idStart;
			while (semi < data.Length && data[semi] >= (byte)'0' && data[semi] <= (byte)'9') semi++;
			if (semi == idStart || semi >= data.Length || data[semi] != (byte)';') continue;

			string id = Encoding.ASCII.GetString(data, idStart, semi - idStart);
			if (id != "9" && id != "777") continue;

			int bodyStart = semi + 1;
			int end = -1;
			for (int j = bodyStart; j < data.Length; j++)
			{
				if (data[j] == 0x07) { end = j; break; }
				if (data[j] == 0x1B && j + 1 < data.Length && data[j + 1] == (byte)'\\') { end = j + 1; break; }
			}
			if (end < 0) continue;

			string payload = Encoding.UTF8.GetString(data, bodyStart, end - bodyStart);
			string title;
			string body;
			if (id == "777")
			{
				string[] parts = payload.Split(';', 3);
				if (parts.Length < 3 || !parts[0].Trim().Equals("notify", StringComparison.OrdinalIgnoreCase))
					continue;
				title = parts[1].Trim();
				body = parts[2].Trim();
			}
			else
			{
				title = "awaex";
				body = payload.Trim();
			}
			if (title.Length == 0 && body.Length == 0) continue;
			(notes ??= new List<(string, string)>()).Add((title, body));
			i = end;
		}
		return new Alerts(bell, notes is not null ? notes : Array.Empty<(string, string)>());
	}
}
