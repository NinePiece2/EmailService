using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace EmailService.Models;

public partial class EmailServiceContext : DbContext
{
    public EmailServiceContext()
    {
    }

    public EmailServiceContext(DbContextOptions<EmailServiceContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Credential> Credentials { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseNpgsql(
            EmailService.AppConfiguration.GetConnectionString(
                "EmailServiceEntities",
                "ConnectionStrings__EmailServiceEntities",
                "EmailServiceEntities")
            ?? throw new InvalidOperationException("EmailServiceEntities connection string is not configured."));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.Entity<Credential>(entity =>
        {
            entity.ToTable("credentials");

            entity.HasKey(e => e.Uid).HasName("PK__Credenti__C5B19602CC1516BE");

            entity.Property(e => e.Uid).HasColumnName("uid");
            entity.Property(e => e.UserName).HasColumnName("username");
            entity.Property(e => e.Password).HasColumnName("password");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
