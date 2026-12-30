using CampusGuard.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<EdgeNode> Nodes => Set<EdgeNode>();
    public DbSet<NodeHeartbeat> NodeHeartbeats => Set<NodeHeartbeat>();
    public DbSet<CampusLocation> Locations => Set<CampusLocation>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<DetectionModel> Models => Set<DetectionModel>();
    public DbSet<DetectionEvent> Events => Set<DetectionEvent>();
    public DbSet<DetectionBox> DetectionBoxes => Set<DetectionBox>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<EdgeNode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(128);
            e.Property(x => x.Description).HasMaxLength(512);
        });

        b.Entity<NodeHeartbeat>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Node).WithMany(n => n.Heartbeats)
                .HasForeignKey(x => x.NodeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.NodeId, x.Id });
            e.Property(x => x.AgentVersion).HasMaxLength(64);
        });

        b.Entity<CampusLocation>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(128);
            e.Property(x => x.Description).HasMaxLength(512);
        });

        b.Entity<Camera>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(128);
            e.Property(x => x.IpAddress).IsRequired().HasMaxLength(64);
            e.Property(x => x.Description).HasMaxLength(512);
            e.HasOne(x => x.Node).WithMany(n => n.Cameras)
                .HasForeignKey(x => x.NodeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Location).WithMany(l => l.Cameras)
                .HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            // 同一节点下通道号唯一
            e.HasIndex(x => new { x.NodeId, x.Channel }).IsUnique();
            e.HasIndex(x => x.LocationId);
        });

        b.Entity<DetectionModel>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(128);
            e.Property(x => x.Version).IsRequired().HasMaxLength(64);
            e.Property(x => x.TaskType).IsRequired().HasMaxLength(64);
            e.Property(x => x.Format).HasMaxLength(32);
            e.Property(x => x.Precision).HasMaxLength(32);
            e.Property(x => x.InputSize).HasMaxLength(32);
            e.Property(x => x.Description).HasMaxLength(512);
            e.HasIndex(x => new { x.Name, x.Version }).IsUnique();
            e.HasIndex(x => x.TaskType);
        });

        b.Entity<DetectionEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.EventType).IsRequired().HasMaxLength(64);
            e.Property(x => x.ModelName).HasMaxLength(128);
            e.Property(x => x.ModelVersion).HasMaxLength(64);
            e.Property(x => x.ModelBackend).HasMaxLength(32);
            e.Property(x => x.SnapshotKey).HasMaxLength(256);
            e.Property(x => x.ReviewStatus).IsRequired().HasMaxLength(32);
            e.Property(x => x.ReviewedBy).HasMaxLength(128);
            e.Property(x => x.ReviewNote).HasMaxLength(512);

            e.HasOne(x => x.Node).WithMany(n => n.Events)
                .HasForeignKey(x => x.NodeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Camera).WithMany(c => c.Events)
                .HasForeignKey(x => x.CameraId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Model).WithMany(m => m.Events)
                .HasForeignKey(x => x.ModelId).OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => x.CameraId);
            e.HasIndex(x => x.EventType);
            e.HasIndex(x => x.ReviewStatus);
            e.HasIndex(x => new { x.CameraId, x.Timestamp });
        });

        b.Entity<DetectionBox>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ClassName).IsRequired().HasMaxLength(64);
            e.HasOne(x => x.Event).WithMany(ev => ev.Detections)
                .HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.EventId);
            e.HasIndex(x => x.ClassName);
        });
    }
}
