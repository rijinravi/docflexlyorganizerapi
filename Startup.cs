
using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.IIS;
using Microsoft.AspNetCore.Identity;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Newtonsoft.Json.Serialization;
using System;
using System.Linq;
using System.Text;

namespace EnterpriseContentOrganizerAPI
{
    public class Startup
    {
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        public void ConfigureServices(IServiceCollection services)
        {
            // Allow one document up to 1 GiB plus multipart/form-data overhead.
            const long maxUploadRequestBytes = 1080033280L;
            services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = maxUploadRequestBytes;
            });
            services.Configure<KestrelServerOptions>(options =>
            {
                options.Limits.MaxRequestBodySize = maxUploadRequestBytes;
            });
            services.Configure<IISServerOptions>(options =>
            {
                options.MaxRequestBodySize = maxUploadRequestBytes;
            });

            var dbConnection = Configuration.GetConnectionString("ConnStr");

            // Database configuration
            services.AddDbContext<DataDbContext>(options =>
            {
                options.UseSqlServer(dbConnection, sql =>
                {
                    // Increased SQL command timeout from 5 to 30 seconds
                    sql.CommandTimeout(30);

                    // Retry transient SQL Server failures
                    sql.EnableRetryOnFailure(
                        maxRetryCount: 3,
                        maxRetryDelay: TimeSpan.FromSeconds(5),
                        errorNumbersToAdd: null);
                });

                options.ConfigureWarnings(w =>
                    w.Throw(RelationalEventId.QueryClientEvaluationWarning));
            });

            services.AddHttpClient();

            services.AddControllers()
                .AddNewtonsoftJson(options =>
                {
                    options.SerializerSettings.ContractResolver =
                        new DefaultContractResolver();
                });

            // Dependency injection
            services.AddScoped<IPasswordHasher<LoginAccount>,
                PasswordHasher<LoginAccount>>();

            services.AddScoped<ILoginaccountService, LoginaccountService>();
            services.AddSingleton<IFileStorageService, AzureBlobFileStorageService>();
            services.AddScoped<IFileService, FileService>();
            services.AddSingleton<IDocumentIndexQueue, DocumentIndexQueue>();
            services.AddHostedService<DocumentIndexBackgroundService>();
            services.AddScoped<IEnterpriseService, EnterpriseService>();
            services.AddScoped<IDepartmentService, DepartmentService>();
            services.AddScoped<ILoginAccountEnterPriseService,
                LoginAccountEnterPriseService>();
            services.AddScoped<ILoginAccountDepartmentService,
                LoginAccountDepartmentService>();
            services.AddScoped<IVedioService, VedioService>();

            services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();

            // CORS configuration
            services.AddCors(options =>
            {
                options.AddPolicy("AllowOrigin", builder =>
                {
                    var allowedOrigins = (Configuration["JWT:AllowCors"] ?? "")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => x.Trim())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .ToArray();

                    builder
                        .WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                });
            });

            // JWT authentication
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.RequireHttpsMetadata = false;
                    options.SaveToken = true;

                    options.TokenValidationParameters =
                        new TokenValidationParameters
                        {
                            ValidateIssuer = true,
                            ValidateAudience = true,
                            ValidateLifetime = true,
                            ValidateIssuerSigningKey = true,

                            ValidIssuer = Configuration["JWT:ValidIssuer"],
                            ValidAudience = Configuration["JWT:ValidAudience"],

                            IssuerSigningKey = new SymmetricSecurityKey(
                                Encoding.UTF8.GetBytes(
                                    Configuration["JWT:Secret"])),

                            ClockSkew = TimeSpan.Zero
                        };
                });

            services.AddAuthorization();

            // Swagger configuration
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "Enterprise Content Organizer API",
                    Version = "v1"
                });

                c.AddSecurityDefinition("Bearer",
                    new OpenApiSecurityScheme
                    {
                        Name = "Authorization",
                        Type = SecuritySchemeType.Http,
                        Scheme = "bearer",
                        BearerFormat = "JWT",
                        In = ParameterLocation.Header,
                        Description =
                            "Enter JWT token only. Do not include the word Bearer."
                    });

                c.AddSecurityRequirement(
                    new OpenApiSecurityRequirement
                    {
                        {
                            new OpenApiSecurityScheme
                            {
                                Reference = new OpenApiReference
                                {
                                    Type = ReferenceType.SecurityScheme,
                                    Id = "Bearer"
                                }
                            },
                            new string[] { }
                        }
                    });
            });
        }

        public void Configure(
            IApplicationBuilder app,
            IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }

            app.UseHttpsRedirection();

            app.UseStaticFiles();

            app.UseRouting();

            app.UseCors("AllowOrigin");

            app.UseAuthentication();

            // A view-as JWT may only perform safe read operations. This is enforced
            // centrally so write endpoints remain protected even if they lack a local check.
            app.Use(async (context, next) =>
            {
                var viewAs = context.User?.FindFirst("df_view_as")?.Value == "true";
                var method = context.Request.Method;
                var isReadOnlyMethod = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
                // These POST routes are query-only endpoints used by the existing
                // dashboard to search documents and load department choices.
                var path = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');
                var isReadOnlyPost = HttpMethods.IsPost(method) &&
                    (path.EndsWith("/FileContent/Search", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith("/Department/GetDepartmentByEnterpriseId", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith("/GetDepartmentByEnterpriseId", StringComparison.OrdinalIgnoreCase));
                if (viewAs && !isReadOnlyMethod && !isReadOnlyPost)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync("{\"message\":\"This preview session is read-only. Return to your account to make changes.\"}");
                    return;
                }
                await next();
            });

            app.UseAuthorization();

            app.UseSwagger();

            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint(
                    "/swagger/v1/swagger.json",
                    "Enterprise Content Organizer API V1");
            });

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }
    }
}
