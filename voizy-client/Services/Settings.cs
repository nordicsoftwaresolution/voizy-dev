namespace maui_blazor_template.Services;

public sealed class Settings
{

	public string PreferredCorrectionService { get; set; } = "Grok-KimiK2-0905-1T-256k-TranscriptionCorrection.cs";

	public string RecordingSaveMode { get; set; } = "notsave";

	// Feature flags - change to true when ready to release
	public static readonly bool IsDictionaryFeatureEnabled = false;

#if DEBUG

	public string DebugAccessToken { get; set; } = "eyJhbGciOiJIUzI1NiIsImtpZCI6Imlwb3lDVEJSTWpHQzc0Qm8iLCJ0eXAiOiJKV1QifQ.eyJpc3MiOiJodHRwczovL2xuaHV5c3V3c3d2ZmpieXlmY21pLnN1cGFiYXNlLmNvL2F1dGgvdjEiLCJzdWIiOiJlN2MzNzUwMS1jMzU4LTQ1MWMtYWMxYy1mYmVjNjkyMDY3MWYiLCJhdWQiOiJhdXRoZW50aWNhdGVkIiwiZXhwIjoxNzcxNzU4ODMyLCJpYXQiOjE3NzE3NTUyMzIsImVtYWlsIjoidmlsaGVsbS5wZXR0ZXJzc29uQG91dGxvb2suY29tIiwicGhvbmUiOiIiLCJhcHBfbWV0YWRhdGEiOnsicHJvdmlkZXIiOiJlbWFpbCIsInByb3ZpZGVycyI6WyJlbWFpbCJdfSwidXNlcl9tZXRhZGF0YSI6eyJlbWFpbF92ZXJpZmllZCI6dHJ1ZX0sInJvbGUiOiJhdXRoZW50aWNhdGVkIiwiYWFsIjoiYWFsMSIsImFtciI6W3sibWV0aG9kIjoib3RwIiwidGltZXN0YW1wIjoxNzcxNzU1MjMxfV0sInNlc3Npb25faWQiOiIzYzliNTdmOC05NmRiLTQ1NjEtODI0Yi1mNDc3YTcyMWYxNzgiLCJpc19hbm9ueW1vdXMiOmZhbHNlfQ.5ZpFgbolJGtrk_ycCBjiKffugu5zzFWF4E6Yuthpkxs";

	public string DebugRefreshToken { get; set; } = "ncnsm36xbq5m";
	
#endif


}






