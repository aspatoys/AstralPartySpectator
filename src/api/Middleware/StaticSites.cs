using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

public static class StaticSites
{
    public static void UseSpectatorStaticSites(this WebApplication app, SecurityManager security, string adminRoot)
    {
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".html"] = "text/html; charset=utf-8";
        contentTypes.Mappings[".js"] = "application/javascript; charset=utf-8";
        contentTypes.Mappings[".css"] = "text/css; charset=utf-8";

        // PhysicalFileProvider and StaticFileMiddleware enforce the directory boundary.
        // Unknown paths fall through to endpoint routing, never to a manually combined path.
        if (Directory.Exists(adminRoot))
        {
            var adminFiles = new PhysicalFileProvider(Path.GetFullPath(adminRoot));
            app.Lifetime.ApplicationStopped.Register(adminFiles.Dispose);
            app.UseWhen(security.IsAdminPort, branch =>
            {
                branch.UseDefaultFiles(new DefaultFilesOptions { FileProvider = adminFiles });
                branch.UseStaticFiles(Options(adminFiles));
            });
        }
        app.UseWhen(ctx => !security.IsAdminPort(ctx), branch =>
        {
            branch.UseDefaultFiles();
            branch.UseStaticFiles(Options(app.Environment.WebRootFileProvider));
        });

        StaticFileOptions Options(IFileProvider provider) => new()
        {
            FileProvider = provider,
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
                file.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable" : "no-cache"
        };
    }
}
