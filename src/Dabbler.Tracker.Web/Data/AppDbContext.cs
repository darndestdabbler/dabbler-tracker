using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<SampleItem> SampleItems => Set<SampleItem>();
}
