using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public sealed class ConsignmentSellerService
{
    private readonly AppDbContext _db;

    public ConsignmentSellerService( AppDbContext db )
    {
        _db = db;
    }

    public async Task<List<ConsignmentSellerDto>> ListAsync( CancellationToken cancellationToken = default )
    {
        List<ConsignmentSeller> rows = await _db.ConsignmentSellers
            .AsNoTracking()
            .OrderBy( x => x.CompanyName )
            .ThenBy( x => x.Id )
            .ToListAsync( cancellationToken );
        return rows.Select( ToDto ).ToList();
    }

    public async Task<ConsignmentSellerDto> GetAsync( int id, CancellationToken cancellationToken = default )
    {
        ConsignmentSeller row = await RequireAsync( id, cancellationToken );
        return ToDto( row );
    }

    public async Task<ConsignmentSellerDto> CreateAsync(
        ConsignmentSellerUpsertRequest request,
        CancellationToken cancellationToken = default )
    {
        DateTime now = DateTime.UtcNow;
        ConsignmentSeller row = new()
        {
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Apply( row, request );
        _db.ConsignmentSellers.Add( row );
        await _db.SaveChangesAsync( cancellationToken );
        return ToDto( row );
    }

    public async Task<ConsignmentSellerDto> UpdateAsync(
        int id,
        ConsignmentSellerUpsertRequest request,
        CancellationToken cancellationToken = default )
    {
        ConsignmentSeller row = await RequireAsync( id, cancellationToken );
        Apply( row, request );
        row.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync( cancellationToken );
        return ToDto( row );
    }

    private async Task<ConsignmentSeller> RequireAsync( int id, CancellationToken cancellationToken )
    {
        ConsignmentSeller? row = await _db.ConsignmentSellers
            .FirstOrDefaultAsync( x => x.Id == id, cancellationToken );
        if (row is null)
        {
            throw new InvalidOperationException( "Прадавец не знойдзены." );
        }

        return row;
    }

    private static void Apply( ConsignmentSeller row, ConsignmentSellerUpsertRequest request )
    {
        string company = (request.CompanyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( company ))
        {
            throw new InvalidOperationException( "Назва кампаніі абавязковая." );
        }

        string country = (request.CountryCode ?? string.Empty).Trim().ToUpperInvariant();
        if (country.Length is < 2 or > 3)
        {
            throw new InvalidOperationException( "Код краіны павінен быць ISO (напр. PL, DE, LT)." );
        }

        string address = (request.Address ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( address ))
        {
            throw new InvalidOperationException( "Адрас абавязковы." );
        }

        string city = (request.City ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( city ))
        {
            throw new InvalidOperationException( "Горад абавязковы." );
        }

        row.CompanyName = company;
        row.Nip = (request.Nip ?? string.Empty).Trim();
        row.CountryCode = country;
        row.Address = address;
        row.City = city;
        row.PostalCode = (request.PostalCode ?? string.Empty).Trim();
        row.Email = string.IsNullOrWhiteSpace( request.Email ) ? null : request.Email.Trim();
        row.Phone = string.IsNullOrWhiteSpace( request.Phone ) ? null : request.Phone.Trim();
    }

    internal static ConsignmentSellerDto ToDto( ConsignmentSeller row ) =>
        new()
        {
            Id = row.Id,
            CompanyName = row.CompanyName,
            Nip = row.Nip,
            CountryCode = row.CountryCode,
            Address = row.Address,
            City = row.City,
            PostalCode = row.PostalCode,
            Email = row.Email,
            Phone = row.Phone,
        };
}
