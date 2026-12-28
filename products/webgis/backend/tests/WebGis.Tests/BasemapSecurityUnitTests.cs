using System.Net;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using WebGis.Host.Data;
using WebGis.Host.Modules.Basemap;
using Xunit;

namespace WebGis.Tests;

public sealed class BasemapSecurityUnitTests
{
    private static IHostEnvironment Env(string name) => new HostingEnvironment
    {
        EnvironmentName = name, ApplicationName = "WebGis.Tests", ContentRootPath = AppContext.BaseDirectory,
        ContentRootFileProvider = new NullFileProvider()
    };

    private static BasemapOptions BaseOptions() => new()
    {
        PreviewSigningKey = "unit-test-preview-key-never-echoed",
        Policies = new Dictionary<string, BasemapPolicyOptions>
        {
            ["standard"] = new() { Title = "استاندارد", RequiredActivities = ["WebGIS.Map.View"], AllowSharedCache = true }
        }
    };

    [Fact]
    public void Production_RejectsPublicConnection_AtStartup_WithoutEchoingSecretsOrUrl()
    {
        var options = BaseOptions();
        options.AllowPublicConnectionsInDevelopment = false;
        options.Connections["public"] = new BasemapConnectionOptions
        {
            Label = "Public", Protocol = "xyz", ServiceKind = "organization", Version = "1", BaseUrl = "https://tiles.example.com",
            PublicNetwork = true,
            Xyz = new BasemapXyzOptions
            {
                Patterns = new() { ["png"] = new() { Title = "png", Template = "/{z}/{x}/{y}.png", Format = "image/png" } },
                Grids = new() { ["g"] = new() }
            },
            Auth = new BasemapUpstreamAuthOptions { Mode = "Bearer", Token = "super-secret-public-token" }
        };
        var ex = Assert.Throws<InvalidOperationException>(() => new BasemapRegistry(Options.Create(options), Env(Environments.Production)));
        Assert.DoesNotContain("super-secret-public-token", ex.Message);
        Assert.DoesNotContain("unit-test-preview-key-never-echoed", ex.Message);
        Assert.DoesNotContain("tiles.example.com", ex.Message);
    }

    [Fact]
    public void Production_RequiresHttps_And_DoesNotAllowExplicitPublicDevelopmentSwitch()
    {
        var options = BaseOptions();
        options.Connections["internal-http"] = new BasemapConnectionOptions
        {
            Label = "Internal", Protocol = "xyz", ServiceKind = "organization", Version = "1", BaseUrl = "http://10.0.0.5",
            Xyz = new BasemapXyzOptions
            {
                Patterns = new() { ["png"] = new() { Title = "png", Template = "/{z}/{x}/{y}.png", Format = "image/png" } },
                Grids = new() { ["g"] = new() }
            }
        };
        var ex = Assert.Throws<InvalidOperationException>(() => new BasemapRegistry(Options.Create(options), Env(Environments.Production)));
        Assert.Contains("TLS", ex.Message);
    }

    [Fact]
    public void Runtime_ValidatesResolvedAddresses_AndOnlyAllowsPublicWithExplicitDevelopmentApproval()
    {
        var blocked = BaseOptions();
        blocked.Connections["hostname"] = new BasemapConnectionOptions
        {
            Label = "Hostname", Protocol = "xyz", ServiceKind = "organization", Version = "1", BaseUrl = "https://tiles.example.com",
            Xyz = new BasemapXyzOptions
            {
                Patterns = new() { ["png"] = new() { Title = "png", Template = "/{z}/{x}/{y}.png", Format = "image/png" } },
                Grids = new() { ["g"] = new() }
            }
        };
        var devBlocked = new BasemapRegistry(Options.Create(blocked), Env(Environments.Development));
        var connection = devBlocked.FindConnection("hostname")!;
        var denied = Assert.Throws<BasemapUpstreamException>(() => devBlocked.ValidateResolvedAddresses(connection, [IPAddress.Parse("8.8.8.8")]));
        Assert.Equal(503, denied.StatusCode);
        Assert.Equal("upstream_destination_denied", denied.Code);
        devBlocked.ValidateResolvedAddresses(connection, [IPAddress.Parse("10.20.30.40"), IPAddress.Parse("127.0.0.1")]);

        var allowed = BaseOptions();
        allowed.AllowPublicConnectionsInDevelopment = true;
        allowed.Connections["public"] = new BasemapConnectionOptions
        {
            Label = "Public Dev", Protocol = "xyz", ServiceKind = "organization", Version = "1", BaseUrl = "https://tiles.example.com",
            PublicNetwork = true,
            Xyz = new BasemapXyzOptions
            {
                Patterns = new() { ["png"] = new() { Title = "png", Template = "/{z}/{x}/{y}.png", Format = "image/png" } },
                Grids = new() { ["g"] = new() }
            }
        };
        var devAllowed = new BasemapRegistry(Options.Create(allowed), Env(Environments.Development));
        devAllowed.ValidateResolvedAddresses(devAllowed.FindConnection("public")!, [IPAddress.Parse("8.8.8.8")]);
        Assert.Throws<InvalidOperationException>(() => new BasemapRegistry(Options.Create(allowed), Env(Environments.Production)));
    }

    [Fact]
    public void GridValidation_RejectsCrsMismatch_AndRegistryRejectsUnknownCrsMetadata()
    {
        var grid = new BasemapGridDocument
        {
            Crs = "EPSG:4326",
            Levels = [new BasemapGridLevel { Level = 0, Resolution = 1000, Origin = [-300000, 300000], TileSize = [256, 256], MatrixSize = [3, 2], Limits = [0, 0, 2, 1] }]
        };
        var error = BasemapDomain.ValidateGrid(grid, [-300000, 0, 300000, 300000], "EPSG:3857");
        Assert.NotNull(error);
        Assert.Contains("CRS", error);
        grid.Crs = "EPSG:3857";
        Assert.Null(BasemapDomain.ValidateGrid(grid, [-300000, 0, 300000, 300000], "EPSG:3857"));

        var options = BaseOptions();
        options.Connections["bad-crs"] = new BasemapConnectionOptions
        {
            Label = "Bad CRS", Protocol = "xyz", ServiceKind = "organization", Version = "1", BaseUrl = "https://internal.example",
            Xyz = new BasemapXyzOptions
            {
                Patterns = new() { ["png"] = new() { Title = "png", Template = "/{z}/{x}/{y}.png", Format = "image/png" } },
                Grids = new() { ["g"] = new() { Crs = "EPSG:4326" } }
            }
        };
        var ex = Assert.Throws<InvalidOperationException>(() => new BasemapRegistry(Options.Create(options), Env(Environments.Development)));
        Assert.Contains("CRS", ex.Message);
    }

    [Fact]
    public void WmtsCapabilitiesParser_ProhibitsDtd_AndRejectsSafely()
    {
        const string xml = """
<?xml version="1.0"?>
<!DOCTYPE Capabilities [ <!ENTITY xxe SYSTEM "file:///etc/passwd"> ]>
<Capabilities xmlns="http://www.opengis.net/wmts/1.0" version="1.0.0"><Contents><Layer><ows:Identifier xmlns:ows="http://www.opengis.net/ows/1.1">&xxe;</ows:Identifier></Layer></Contents></Capabilities>
""";
        var ex = Assert.Throws<BasemapUpstreamException>(() => WmtsCapabilitiesParser.Parse(xml, "EPSG:3857"));
        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("capabilities_invalid", ex.Code);
        Assert.DoesNotContain("root:", ex.Message);
    }

    [Fact]
    public void WmtsRestAdapter_UsesOnlyServerApprovedPattern_AndStoredMatrixIdentifier()
    {
        var options = BaseOptions();
        options.Connections["wmts-rest"] = new BasemapConnectionOptions
        {
            Label = "WMTS REST", Protocol = "wmts", ServiceKind = "organization", Version = "1", BaseUrl = "https://gis.internal.example",
            Wmts = new BasemapWmtsOptions
            {
                CapabilitiesPath = "/wmts?SERVICE=WMTS&REQUEST=GetCapabilities&VERSION=1.0.0", Mode = "REST", KvpPath = "/wmts",
                RestPattern = "/wmts-rest/{matrixSet}/{matrix}/{row}/{col}.{ext}"
            }
        };
        var registry = new BasemapRegistry(Options.Create(options), Env(Environments.Production));
        var connection = registry.FindConnection("wmts-rest")!;
        var revision = new BasemapRevision
        {
            Protocol = "wmts",
            OptionsJson = JsonSerializer.Serialize(new WmtsRevisionOptions { Layer = "layer-a", Style = "default", Format = "image/png", MatrixSet = "Grid3857" }, BasemapDomain.StorageJson)
        };
        var grid = new BasemapGridDocument
        {
            Crs = "EPSG:3857",
            Levels = [new BasemapGridLevel { Level = 0, Resolution = 1000, Origin = [-300000, 300000], TileSize = [256, 256], MatrixSize = [3, 2], Limits = [0, 0, 2, 1], MatrixId = "mtx:non-numeric" }]
        };
        var uri = BasemapUpstreamClient.BuildTileUri(connection, revision, grid, grid.Levels[0], 2, 1);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("gis.internal.example", uri.Host);
        Assert.StartsWith("/wmts-rest/Grid3857/", uri.AbsolutePath);
        Assert.EndsWith("/1/2.png", uri.AbsolutePath);
        Assert.Contains("mtx", Uri.UnescapeDataString(uri.AbsolutePath));
        Assert.DoesNotContain("evil", uri.AbsoluteUri);
    }

}
