using Erio.Application.Capture;
using Microsoft.Extensions.DependencyInjection;

namespace Erio.Application.Jobs;

public static class CaptureJobRegistration
{
    public static IServiceCollection AddCaptureJobs(this IServiceCollection services)
    {
        services.AddScoped<CaptureService>();
        services.AddScoped<CaptureErasure>();
        services.AddScoped<JobLedger>();
        services.AddScoped<JobService>();
        services.AddScoped<JobProcessor>();
        services.AddScoped<JobNotifications>();
        services.AddScoped<IJobHandler, TranscriptionJobHandler>();
        services.AddScoped<JobHandlerRegistry>();
        return services;
    }
}
