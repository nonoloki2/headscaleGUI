namespace HeadscaleGui.Headscale;

internal static class DemoData
{
    public static readonly Account[] Users =
    [
        new("1", "ana", "Ana Ribeiro", "ana@lab.example"),
        new("2", "bruno", "Bruno Santos", "bruno@lab.example"),
        new("3", "infra", "Infraestrutura")
    ];

    public static readonly Machine[] Machines =
    [
        new() { Id = "1", Name = "vdi-router-01", User = Users[2], Online = true,
            IpAddresses = ["100.64.0.3", "fd7a:115c:a1e0::3"], Tags = ["tag:router"],
            AvailableRoutes = ["10.20.0.0/24"], ApprovedRoutes = ["10.20.0.0/24"] },
        new() { Id = "2", Name = "vdi-router-02", User = Users[2], Online = true,
            IpAddresses = ["100.64.0.4"], Tags = ["tag:router"],
            AvailableRoutes = ["10.20.0.0/24", "0.0.0.0/0", "::/0"], ApprovedRoutes = ["10.20.0.0/24"] },
        new() { Id = "3", Name = "workstation-ana", User = Users[0], Online = true, IpAddresses = ["100.64.0.5"] },
        new() { Id = "4", Name = "notebook-bruno", User = Users[1], IpAddresses = ["100.64.0.6"],
            LastSeen = DateTimeOffset.UtcNow.AddHours(-2), Expiry = DateTimeOffset.UtcNow.AddDays(5) },
        new() { Id = "5", Name = "build-agent-01", User = Users[2], IpAddresses = ["100.64.0.7"], Tags = ["tag:build"],
            LastSeen = DateTimeOffset.UtcNow.AddMinutes(-40) }
    ];

    public const string Policy = """
        {
          "tagOwners": {
            "tag:router": ["infra@"]
          },
          "acls": [
            {
              "action": "accept",
              "src": ["ana@", "bruno@"],
              "dst": ["10.20.0.0/24:443"]
            }
          ]
        }
        """;
}

