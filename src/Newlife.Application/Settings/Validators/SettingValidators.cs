using FluentValidation;
using Newlife.Application.Settings.DTOs;

namespace Newlife.Application.Settings.Validators;

public sealed class UpdateSettingRequestValidator : AbstractValidator<UpdateSettingRequest>
{
    public UpdateSettingRequestValidator()
    {
        RuleFor(request => request.Value)
            .NotEmpty()
            .MaximumLength(2000);
    }
}
