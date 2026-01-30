using Microsoft.Extensions.Logging;

namespace maui_blazor_template;

public partial class MainPage : ContentPage
{
	private readonly ILogger<MainPage> _logger;

	public MainPage(ILogger<MainPage> logger)
	{
		_logger = logger;
		InitializeComponent();
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		
	}
}
