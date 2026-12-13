namespace Firefly.Api.Seeders;

public class SeedManager
{
    private readonly RoleSeeder _roleSeeder;
    private readonly AdminSeeder _adminSeeder;
    private readonly TransportModeSeeder _transportModeSeeder;

    public SeedManager(
        RoleSeeder roleSeeder,
        AdminSeeder adminSeeder,
        TransportModeSeeder transportModeSeeder)
    {
        _roleSeeder = roleSeeder;
        _adminSeeder = adminSeeder;
        _transportModeSeeder = transportModeSeeder;
    }

    public async Task Seed()
    {
        await _roleSeeder.SeedRolesAsync();
        await _adminSeeder.SeedAdminAsync();
        await _transportModeSeeder.SeedTransportModesAsync();
    }
}