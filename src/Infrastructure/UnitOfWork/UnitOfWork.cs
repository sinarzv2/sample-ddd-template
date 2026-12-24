using Application.UnitOfWork;
using Common.Models;
using Domain.IRepository;
using Infrastructure.Persistance;
using Infrastructure.Repository;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.UnitOfWork;

internal class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;
    private UserRepository? _userRepository;
    private RoleRepository? _roleRepository;
    private UserClaimRepository? _userClaimRepository;
    public UnitOfWork(ApplicationDbContext databaseContext)
    {
        _context = databaseContext;
    }


    public IUserRepository UserRepository => _userRepository ??= new UserRepository(_context);

    public IRoleRepository RoleRepository => _roleRepository ??= new RoleRepository(_context);

    public IUserClaimRepository UserClaimRepository => _userClaimRepository ??= new UserClaimRepository(_context);

    public async Task CommitChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<FluentResult> ExecuteInTransactionAsync(
        Func<Task<FluentResult>> operation, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var committed = false;
        try
        {
            var result = await operation();
            if (result.IsSuccess)
            {
                await transaction.CommitAsync(cancellationToken);
                committed = true;
            }

            return result;
        }
        finally
        {
            if (!committed)
            {
                // Identity may already have saved changes inside the transaction.
                _context.ChangeTracker.Clear();
            }
        }
    }

    public void Dispose()
    {
        Dispose(true);

        GC.SuppressFinalize(this);
    }
    public bool IsDisposed { get; protected set; }
    protected virtual void Dispose(bool disposing)
    {
        if (IsDisposed)
        {
            return;
        }
        if (disposing)
        {
            _context?.Dispose();
        }

        IsDisposed = true;
    }
}
