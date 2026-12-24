using Microsoft.Xrm.Sdk.Query;
using System;
using System.ServiceModel;
using System.Linq;
using System.Xml.Linq;

namespace DG.Tools.XrmMockup {
    internal static class XmlHandling {

        public static QueryExpression FetchXmlToQueryExpression(string fetchXml) {
            var query = new QueryExpression();
            var fetch = XElement.Parse(fetchXml);
            var entity = fetch.Element("entity");
            var logicalName = entity.Attribute("name");
            var page = fetch.Attribute("page");
            var count = fetch.Attribute("count");

            query.EntityName = logicalName.Value;

            query.ColumnSet = new ColumnSet();
            if (entity.Element("all-attributes") != null) {
                query.ColumnSet.AllColumns = true;
            }
            var aggregate = IsTrue(fetch.Attribute("aggregate"));
            AddColumns(query.ColumnSet, entity, aggregate);

            if (entity.Element("filter") != null) {
                query.Criteria = FilterExpFromXml(entity.Element("filter").ToString());
            }

            var top = fetch.Attribute("top");
            if (top != null) query.TopCount = int.Parse(top.Value);
            if (count != null || page != null) {
                query.PageInfo = new PagingInfo {
                    PageNumber = page == null ? 1 : int.Parse(page.Value),
                    Count = count == null ? 5000 : int.Parse(count.Value),
                    PagingCookie = (string)fetch.Attribute("paging-cookie")
                };
                if (query.PageInfo.PageNumber < 1 || query.PageInfo.Count < 1)
                    throw new FaultException("FetchXML page and count must be positive.");
            }
            query.PageInfo.ReturnTotalRecordCount = (string)fetch.Attribute("returntotalrecordcount") == "true";

            foreach (var order in entity.Elements("order")) {
                var orderExp = new OrderExpression() {
                    AttributeName = (string)order.Attribute("attribute"),
                    Alias = (string)order.Attribute("alias"),
                    OrderType = order.Attribute("descending") == null || order.Attribute("descending").Value == "false" ? OrderType.Ascending : OrderType.Descending
                };
                query.Orders.Add(orderExp);
            }

            foreach (var linkEntity in entity.Elements("link-entity")) {
                query.LinkEntities.Add(LinkEntityFromXml(logicalName.Value, linkEntity.ToString(), aggregate));
            }

            return query;
        }

        // XML Schema booleans: FetchXML accepts 1 and 0 as well.
        private static bool IsTrue(XAttribute attribute) => attribute != null && (attribute.Value == "true" || attribute.Value == "1");

        private static void AddColumns(ColumnSet columns, XElement table, bool aggregate) {
            foreach (var column in table.Elements("attribute")) {
                if (aggregate) {
                    columns.AttributeExpressions.Add(AggregateColumnFromXml(column));
                } else {
                    columns.Columns.Add(column.Attribute("name").Value);
                }
            }
        }

        // An aggregate fetch consists of group-by columns and aggregated columns, each with an alias.
        private static XrmAttributeExpression AggregateColumnFromXml(XElement column) {
            if (column.Attribute("rowaggregate") != null)
                throw new NotImplementedException("rowaggregate in FetchXML is not supported.");
            if (IsTrue(column.Attribute("distinct")))
                throw new NotImplementedException("Aggregating distinct values in FetchXML is not supported.");

            return new XrmAttributeExpression {
                AttributeName = column.Attribute("name").Value,
                Alias = (string)column.Attribute("alias"),
                HasGroupBy = IsTrue(column.Attribute("groupby")),
                AggregateType = AggregateTypeFromXml((string)column.Attribute("aggregate")),
                DateTimeGrouping = DateGroupingFromXml((string)column.Attribute("dategrouping"))
            };
        }

        private static XrmAggregateType AggregateTypeFromXml(string aggregate) {
            switch (aggregate) {
                case null: return XrmAggregateType.None;
                case "count": return XrmAggregateType.Count;
                case "countcolumn": return XrmAggregateType.CountColumn;
                case "sum": return XrmAggregateType.Sum;
                case "avg": return XrmAggregateType.Avg;
                case "min": return XrmAggregateType.Min;
                case "max": return XrmAggregateType.Max;
                default: throw new FaultException($"Invalid value '{aggregate}' for aggregate.");
            }
        }

        private static XrmDateTimeGrouping DateGroupingFromXml(string dateGrouping) {
            switch (dateGrouping) {
                case null: return XrmDateTimeGrouping.None;
                case "day": return XrmDateTimeGrouping.Day;
                case "week": return XrmDateTimeGrouping.Week;
                case "month": return XrmDateTimeGrouping.Month;
                case "quarter": return XrmDateTimeGrouping.Quarter;
                case "year": return XrmDateTimeGrouping.Year;
                case "fiscal-period": return XrmDateTimeGrouping.FiscalPeriod;
                case "fiscal-year": return XrmDateTimeGrouping.FiscalYear;
                default: throw new FaultException($"Invalid value '{dateGrouping}' for dategrouping.");
            }
        }

        public static FilterExpression FilterExpFromXml(string filterXml, string currentEntity = null) {
            var filter = XElement.Parse(filterXml);
            var filterExp = new FilterExpression();

            if (filter.Attribute("type") == null || filter.Attribute("type").Value == "and") {
                filterExp.FilterOperator = LogicalOperator.And;
            } else if (filter.Attribute("type").Value == "or") {
                filterExp.FilterOperator = LogicalOperator.Or;
            }

            foreach (var condition in filter.Elements("condition")) {
                var attr = condition.Attribute("attribute").Value;
                var entityName = condition.Attribute("entityname")?.Value ?? currentEntity;
                var op = Mappings.ConditionalOperator[condition.Attribute("operator").Value];
                object[] values = null;
                if (condition.HasElements) {
                    values = condition.Elements("value")
                        .Select(v => v.Value)
                        .ToArray();
                }
                else if (condition.Attribute("value") != null) { 
                    values = new[] { condition.Attribute("value").Value };
                }
                filterExp.AddCondition(entityName, attr, op, values);
            }

            foreach (var subFilter in filter.Elements("filter")) {
                filterExp.AddFilter(FilterExpFromXml(subFilter.ToString(), currentEntity));
            }

            return filterExp;
        }

        public static LinkEntity LinkEntityFromXml(string parentLogicalName, string linkXml, bool aggregate = false) {
            var link = XElement.Parse(linkXml);
            var joinOperator = link.Attribute("link-type");

            var linkEntity = new LinkEntity() {
                EntityAlias = link.Attribute("alias")?.Value ?? link.Attribute("name").Value,
                LinkFromEntityName = parentLogicalName,
                LinkFromAttributeName = link.Attribute("to").Value,
                LinkToEntityName = link.Attribute("name").Value,
                LinkToAttributeName = link.Attribute("from").Value,
                Columns = new ColumnSet()
            };

            if (link.Element("all-attributes") != null) {
                linkEntity.Columns.AllColumns = true;
            }

            AddColumns(linkEntity.Columns, link, aggregate);

            if (joinOperator == null || joinOperator.Value == "inner") {
                linkEntity.JoinOperator = JoinOperator.Inner;
            } else if (joinOperator.Value == "outer") {
                linkEntity.JoinOperator = JoinOperator.LeftOuter;
            } else if (joinOperator.Value == "natural") {
                linkEntity.JoinOperator = JoinOperator.Natural;
            } else if (joinOperator.Value == "notany") {
                linkEntity.JoinOperator = JoinOperator.NotAny;
            }

            if (link.Element("filter") != null) {
                linkEntity.LinkCriteria = FilterExpFromXml(link.Element("filter").ToString(), linkEntity.EntityAlias);
            }

            foreach (var subLink in link.Elements("link-entity")) {
                linkEntity.LinkEntities.Add(LinkEntityFromXml(parentLogicalName, subLink.ToString(), aggregate));
            }

            return linkEntity;


        }
    }
}
