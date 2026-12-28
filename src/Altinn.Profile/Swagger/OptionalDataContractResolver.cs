#nullable enable
using System;
using System.Linq;

using Altinn.Profile.Core.Utils;

using Swashbuckle.AspNetCore.SwaggerGen;

namespace Altinn.Profile.Swagger
{
    /// <summary>
    /// Describes properties of type <see cref="Optional{T}"/> as the value itself in the OpenAPI document,
    /// since <see cref="OptionalJsonConverter{T}"/> reads and writes the value and not the wrapper.
    /// </summary>
    /// <param name="inner">The resolver that describes the types.</param>
    public class OptionalDataContractResolver(ISerializerDataContractResolver inner) : ISerializerDataContractResolver
    {
        /// <inheritdoc/>
        public DataContract GetDataContractForType(Type type)
        {
            DataContract contract = inner.GetDataContractForType(type);
            if (contract.ObjectProperties?.Any(property => IsOptional(property.MemberType)) != true)
            {
                return contract;
            }

            return DataContract.ForObject(
                contract.UnderlyingType,
                contract.ObjectProperties.Select(property => IsOptional(property.MemberType) ? Unwrap(property) : property),
                contract.ObjectExtensionDataType,
                contract.ObjectTypeNameProperty,
                contract.ObjectTypeNameValue,
                contract.JsonConverter);
        }

        private static bool IsOptional(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Optional<>);

        // An explicit null is a value of its own, and the converter accepts it for every T.
        private static DataProperty Unwrap(DataProperty property) => new(
            property.Name,
            property.MemberType.GetGenericArguments()[0],
            property.IsRequired,
            isNullable: true,
            property.IsReadOnly,
            property.IsWriteOnly,
            property.MemberInfo);
    }
}
