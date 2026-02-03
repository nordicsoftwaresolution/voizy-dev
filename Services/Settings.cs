namespace maui_blazor_template.Services;

public sealed class Settings
{

	public string PreferredCorrectionService { get; set; } = "Grok-KimiK2-0905-1T-256k-TranscriptionCorrection.cs";

	public string RecordingSaveMode { get; set; } = "save";

	// Feature flags - change to true when ready to release
	public static readonly bool IsDictionaryFeatureEnabled = false;

#if DEBUG

	public string DebugAccessToken { get; set; } = "eyJhbGciOiJIUzI1NiIsImtpZCI6Imlwb3lDVEJSTWpHQzc0Qm8iLCJ0eXAiOiJKV1QifQ.eyJpc3MiOiJodHRwczovL2xuaHV5c3V3c3d2ZmpieXlmY21pLnN1cGFiYXNlLmNvL2F1dGgvdjEiLCJzdWIiOiJlN2MzNzUwMS1jMzU4LTQ1MWMtYWMxYy1mYmVjNjkyMDY3MWYiLCJhdWQiOiJhdXRoZW50aWNhdGVkIiwiZXhwIjoxNzY5OTU4MjE3LCJpYXQiOjE3Njk5NTQ2MTcsImVtYWlsIjoidmlsaGVsbS5wZXR0ZXJzc29uQG91dGxvb2suY29tIiwicGhvbmUiOiIiLCJhcHBfbWV0YWRhdGEiOnsicHJvdmlkZXIiOiJlbWFpbCIsInByb3ZpZGVycyI6WyJlbWFpbCJdfSwidXNlcl9tZXRhZGF0YSI6eyJlbWFpbF92ZXJpZmllZCI6dHJ1ZX0sInJvbGUiOiJhdXRoZW50aWNhdGVkIiwiYWFsIjoiYWFsMSIsImFtciI6W3sibWV0aG9kIjoib3RwIiwidGltZXN0YW1wIjoxNzY5OTU0NjA5fV0sInNlc3Npb25faWQiOiJiOWVjMjI4Yy03ZjU0LTQyODEtYTA2Zi1iMDE2NjhiNzQ0OGYiLCJpc19hbm9ueW1vdXMiOmZhbHNlfQ.L5cSS-l7uyGrDupMb1qQ6G1vEF93Agmw572OpZfB9XE";

	public string DebugRefreshToken { get; set; } = "zm4m4lrxnck3";
	
#endif
}
