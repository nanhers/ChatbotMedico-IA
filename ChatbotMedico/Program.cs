using ChatbotMedico.Client.CalendarClient;
using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.Client.GoogleCloudTask;
using ChatbotMedico.Client.GoogleCloudTask.Interfaces;
using ChatbotMedico.Client.LLMClient;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.Client.MessageClient;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.Application.Interfaces;
using Google.Cloud.Firestore;
using Google.Cloud.Firestore.V1;
using Google.Cloud.Tasks.V2;
using Grpc.Net.Client;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Obtener el puerto desde la variable de entorno PORT (Cloud Run asigna 8080 por defecto)
var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://*:{port}");

builder.Services.AddControllers();

// Swagger / OpenAPI (solo requiere el paquete Swashbuckle.AspNetCore)
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// FirestoreDb
builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("FirestoreDb");
    logger.LogInformation("Using Firestore via ADC");
    return FirestoreDb.Create();
});

// DI
builder.Services.AddSingleton<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator, ChatbotMedico.Services.MetaWebhookSignatureValidator>();
builder.Services.AddScoped<ChatbotMedico.Services.Interfaces.IWebhookGatewayService, ChatbotMedico.Services.WebhookGatewayService>();
builder.Services.AddScoped<ChatbotMedico.Services.Interfaces.ICalendarService, ChatbotMedico.Services.CalendarService>();
builder.Services.AddScoped<ChatbotMedico.Services.Interfaces.IAvailabilityService, ChatbotMedico.Services.AvailabilityService>();
var chatHistoryProvider = builder.Configuration["Repository:Provider"] ?? "Firestore";
if (string.Equals(chatHistoryProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IChatHistoryRepository, ChatbotMedico.Repository.SqlServerChatHistoryRepository>();
}
else
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IChatHistoryRepository, ChatbotMedico.Repository.FirestoreChatHistoryRepository>();
}
builder.Services.AddScoped<ChatbotMedico.Services.Interfaces.IChatHistoryService, ChatbotMedico.Services.ChatHistoryService>();

// Catálogos (Sedes)
var sedesProvider = builder.Configuration["Repository:SedesProvider"] ?? "Firestore";
if (string.Equals(sedesProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.ISedesRepository, ChatbotMedico.Repository.SqlServerSedesRepository>();
}
else
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.ISedesRepository, ChatbotMedico.Repository.FirestoreSedesRepository>();
}

// Catálogos (Médicos)
var medicosProvider = builder.Configuration["Repository:MedicosProvider"] ?? sedesProvider;
if (string.Equals(medicosProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IMedicosRepository, ChatbotMedico.Repository.SqlServerMedicosRepository>();
}
else
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IMedicosRepository, ChatbotMedico.Repository.FirestoreMedicosRepository>();
}

// Catálogos (Personal Administrativo)
var personalAdministrativoProvider = builder.Configuration["Repository:PersonalAdministrativoProvider"] ?? sedesProvider;
if (string.Equals(personalAdministrativoProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IPersonalAdministrativoRepository, ChatbotMedico.Repository.SqlServerPersonalAdministrativoRepository>();
}
else
{
    builder.Services.AddScoped<ChatbotMedico.Repository.Interfaces.IPersonalAdministrativoRepository, ChatbotMedico.Repository.FirestorePersonalAdministrativoRepository>();
}

// Task Dispatcher
var useTaskDispatcherMock = builder.Configuration.GetValue<bool>("Mocks:UseTaskDispatcherMock");
if (useTaskDispatcherMock)
{
    builder.Services.AddHttpClient(nameof(MockTaskDispatcherClient));
    builder.Services.AddSingleton<ITaskDispatcherClient, MockTaskDispatcherClient>();
}
else
{
    // Google Cloud Tasks
    builder.Services.AddSingleton(sp => CloudTasksClient.Create());
    builder.Services.AddSingleton<ITaskDispatcherClient, GoogleCloudTasksDispatcherClient>();
}

var useCalendarMock = builder.Configuration.GetValue<bool>("Mocks:UseCalendarMock");
if (useCalendarMock)
{
    builder.Services.AddScoped<ICalendarClient, MockCalendarClient>();
}
else
{
    builder.Services.AddScoped<ICalendarClient, GoogleCalendarClient>();
}

// WhatsApp messaging
var useWhatsAppMock = builder.Configuration.GetValue<bool>("Mocks:UseWhatsAppMock");
if (useWhatsAppMock)
{
    builder.Services.AddScoped<IMessageClient, MockMessageClient>();
}
else
{
    builder.Services.AddScoped<IMessageClient, ChatbotMedico.Client.WhatsApp.WhatsAppMessageClient>();
}

// AI
var useLlmMock = builder.Configuration.GetValue<bool>("Mocks:UseLlmMock");
if (useLlmMock)
{
    builder.Services.AddSingleton<ILlmClient, MockLlmClient>();
}
else
{
    builder.Services.AddSingleton<ILlmClient, ChatbotMedico.Client.Gemini.GeminiLlmClient>();
}

builder.Services.AddScoped<ILlmToolOrchestrator, ChatbotMedico.Application.LlmToolOrchestrator>();

builder.Services.AddScoped<ChatbotMedico.Application.ChatBot>();

var app = builder.Build();

// Swagger UI solo en Development (local)
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Configurar ASP.NET Core para que confíe en el Proxy Inverso de Google Cloud Run
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

// ASEGÚRATE DE QUE ESTA LÍNEA SIGA COMENTADA O ELIMINADA:
// app.UseHttpsRedirection();

app.UseAuthorization();
app.MapControllers();

app.Run();