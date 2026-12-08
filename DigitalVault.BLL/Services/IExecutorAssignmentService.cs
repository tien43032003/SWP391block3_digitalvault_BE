using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IExecutorAssignmentService
{
    Task<List<ExecutorAssignmentDetailDto>> GetMyAssignmentsAsync(CancellationToken cancellationToken = default);
    Task<ExecutorAssignmentDetailDto> AcceptAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default);
    Task<ExecutorAssignmentDetailDto> DeclineAssignmentAsync(int assignmentId, DeclineExecutorAssignmentDto dto, CancellationToken cancellationToken = default);
    Task<ExecutorAssignmentDetailDto> UpdateTermsAsync(int assignmentId, UpdateExecutorAssignmentTermsDto dto, CancellationToken cancellationToken = default);
    Task<List<ExecutorBenefitDto>> GetMyBenefitsAsync(CancellationToken cancellationToken = default);
}
