using PnP.Core.Services.Core.CSOM.QueryAction;
using PnP.Core.Services.Core.CSOM.QueryIdentities;
using PnP.Core.Services.Core.CSOM.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PnP.Core.Services.Core.CSOM.Requests.Terms
{
    internal sealed class GetTermLabelByIdRequest : IRequest<string>
    {
        private readonly Guid termId;

        internal GetTermLabelByIdRequest(Guid termId)
        {
            this.termId = termId;
        }

        public string Result { get; private set; }

        internal bool ResponseProcessed { get; private set; }

        internal int QueryActionId { get; private set; }

        public List<ActionObjectPath> GetRequest(IIdProvider idProvider)
        {
            var session = new StaticMethodPath
            {
                Id = idProvider.GetActionId(),
                Name = "GetTaxonomySession",
                TypeId = "{981cbc68-9edc-4f8d-872f-71146fcbb84f}",
                Parameters = new MethodParameter { Properties = new List<Parameter>() }
            };
            var store = new ObjectPathMethod
            {
                Id = idProvider.GetActionId(),
                ParentId = session.Id,
                Name = "GetDefaultSiteCollectionTermStore",
                Parameters = new MethodParameter { Properties = new List<Parameter>() }
            };
            var term = new ObjectPathMethod
            {
                Id = idProvider.GetActionId(),
                ParentId = store.Id,
                Name = "GetTerm",
                Parameters = new MethodParameter
                {
                    Properties = new List<Parameter>
                    {
                        new Parameter { Type = "Guid", Value = termId }
                    }
                }
            };
            QueryActionId = idProvider.GetActionId();

            return new List<ActionObjectPath>
            {
                new ActionObjectPath { ObjectPath = session },
                new ActionObjectPath { ObjectPath = store },
                new ActionObjectPath
                {
                    ObjectPath = term,
                    Action = new QueryAction.QueryAction
                    {
                        Id = QueryActionId,
                        ObjectPathId = term.Id.ToString(),
                        SelectQuery = new SelectQuery
                        {
                            SelectAllProperties = false,
                            Properties = new List<Property> { new Property { Name = "Name" } }
                        }
                    }
                }
            };
        }

        public void ProcessResponse(string response)
        {
            Result = null;
            ResponseProcessed = false;
            if (string.IsNullOrWhiteSpace(response))
            {
                throw new InvalidDataException("SharePoint returned an empty taxonomy label response.");
            }

            try
            {
                using var document = JsonDocument.Parse(response);
                var results = document.RootElement;
                if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0 ||
                    results.GetArrayLength() % 2 == 0 || results[0].ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("SharePoint returned an invalid taxonomy label response.");
                }

                for (int index = 1; index < results.GetArrayLength(); index += 2)
                {
                    if (results[index].ValueKind != JsonValueKind.Number || !results[index].TryGetInt32(out int actionId))
                    {
                        throw new InvalidDataException("SharePoint returned an invalid taxonomy label action ID.");
                    }

                    if (actionId != QueryActionId)
                    {
                        continue;
                    }

                    var term = results[index + 1];
                    if (term.ValueKind == JsonValueKind.Null ||
                        (term.ValueKind == JsonValueKind.Object &&
                         term.TryGetProperty("IsNull", out var isNull) && isNull.ValueKind == JsonValueKind.True))
                    {
                        ResponseProcessed = true;
                        return;
                    }

                    if (term.ValueKind != JsonValueKind.Object ||
                        !term.TryGetProperty("Name", out var name) || name.ValueKind != JsonValueKind.String ||
                        string.IsNullOrEmpty(name.GetString()))
                    {
                        throw new InvalidDataException($"SharePoint returned an invalid taxonomy label for action {QueryActionId}.");
                    }

                    Result = name.GetString();
                    ResponseProcessed = true;
                    return;
                }

                throw new InvalidDataException($"SharePoint did not return taxonomy label action {QueryActionId}.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("SharePoint returned invalid JSON for the taxonomy label lookup.", exception);
            }
        }
    }
}
