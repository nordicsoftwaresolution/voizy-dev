namespace maui_blazor_template.Services;

public sealed class Settings
{

	public string PreferredCorrectionService { get; set; } = "Grok-KimiK2-0905-1T-256k-TranscriptionCorrection.cs";

	public string RecordingSaveMode { get; set; } = "save";

	// Feature flags - change to true when ready to release
	public static readonly bool IsDictionaryFeatureEnabled = false;

#if DEBUG

	public string DebugAccessToken { get; set; } = "eyJhbGciOiJIUzI1NiIsImtpZCI6Imlwb3lDVEJSTWpHQzc0Qm8iLCJ0eXAiOiJKV1QifQ.eyJpc3MiOiJodHRwczovL2xuaHV5c3V3c3d2ZmpieXlmY21pLnN1cGFiYXNlLmNvL2F1dGgvdjEiLCJzdWIiOiJlN2MzNzUwMS1jMzU4LTQ1MWMtYWMxYy1mYmVjNjkyMDY3MWYiLCJhdWQiOiJhdXRoZW50aWNhdGVkIiwiZXhwIjoxNzY5OTUzMDM2LCJpYXQiOjE3Njk5NDk0MzYsImVtYWlsIjoidmlsaGVsbS5wZXR0ZXJzc29uQG91dGxvb2suY29tIiwicGhvbmUiOiIiLCJhcHBfbWV0YWRhdGEiOnsicHJvdmlkZXIiOiJlbWFpbCIsInByb3ZpZGVycyI6WyJlbWFpbCJdfSwidXNlcl9tZXRhZGF0YSI6eyJlbWFpbF92ZXJpZmllZCI6dHJ1ZX0sInJvbGUiOiJhdXRoZW50aWNhdGVkIiwiYWFsIjoiYWFsMSIsImFtciI6W3sibWV0aG9kIjoib3RwIiwidGltZXN0YW1wIjoxNzY5OTQ5NDA5fV0sInNlc3Npb25faWQiOiIwNmVlMWU1NC0zMDNkLTQ4ZGItODM5OC04OWQzMTZlMWRmZDUiLCJpc19hbm9ueW1vdXMiOmZhbHNlfQ.tKSEMrdryam772XW88gfPTdkZOsP__u8hs0D0yFKDkM";

	public string DebugRefreshToken { get; set; } = "lmqboy6zgxqc";
	
#endif
}
