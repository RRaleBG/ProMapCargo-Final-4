using Android.App;
using Android.Runtime;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile;

[Application]
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
		// Crash hooks first thing in the process: a crash during start-up (DI, App, first page)
		// or in Java code is written to the phone and sent to the server (web: Greške sa telefona).
		AppDomain.CurrentDomain.UnhandledException += (_, e) =>
		{
			if (e.ExceptionObject is Exception ex)
			{
				ErrorReporter.RecordCrash(ex, "Aplikacija");
			}
		};
		TaskScheduler.UnobservedTaskException += (_, e) =>
		{
			ErrorReporter.RecordCrash(e.Exception, "Pozadinski zadatak");
			e.SetObserved();
		};
		// An exception crossing into Java would close the app: recorded and handled, the app stays open.
		AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
		{
			ErrorReporter.RecordCrash(e.Exception, "Android");
			e.Handled = true;
		};
	}

	public override void OnCreate()
	{
		base.OnCreate();
		// New version notice at the top of the phone, also while the app is not in use.
		UpdateCheckWorker.Schedule(this);
		// What is new for the signed-in user (trip, route, alerts, messages, approvals), every 15 minutes.
		NotificationSyncWorker.Schedule(this);
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
