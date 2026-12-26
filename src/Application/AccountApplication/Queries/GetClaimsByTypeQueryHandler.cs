using Application.AccountApplication.Dtos;
using Application.UnitOfWork;
using Common.Models;
using Domain.SeedWork;
using MapsterMapper;

namespace Application.AccountApplication.Queries;

public class GetClaimsByTypeQueryHandler : IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;

    public GetClaimsByTypeQueryHandler(IUnitOfWork unitOfWork, IMapper mapper)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
    }

    public async Task<FluentResult<List<ClaimDto>>> Handle(GetClaimsByTypeQuery request, CancellationToken cancellationToken)
    {
        var claims = await _unitOfWork.UserClaimRepository.GetClaimsByType(request.UserId, request.Type, cancellationToken);
        var result = new FluentResult<List<ClaimDto>>();
        result.SetData(_mapper.Map<List<ClaimDto>>(claims));
        return result;
    }
}
