using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class SeedCustomerProjectLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // New lookup values are seeded only when an organisation is set up, so organisations that
            // already exist get the customer, project and partner lists here. Values already present
            // (by list and code) are left alone, including any the organisation renamed.
            migrationBuilder.Sql("""
                INSERT INTO [mdm].[LookupValue] ([Id], [ListCode], [Code], [Label], [ParentCode], [SortOrder], [IsSystem], [TenantId], [IsActive], [IsDeleted], [CreatedBy], [CreatedDate])
                SELECT NEWID(), d.[ListCode], d.[Code], d.[Label], NULL, d.[SortOrder], 1, t.[TenantId], 1, 0, '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME()
                FROM (SELECT DISTINCT [TenantId] FROM [mdm].[LookupValue]) t
                CROSS JOIN (VALUES
                    (N'customer-geography', N'AFRICA', N'Africa', 10),
                    (N'customer-geography', N'APAC_OUTSIDE_INDIA', N'APAC (outside India)', 20),
                    (N'customer-geography', N'CANADA', N'Canada', 30),
                    (N'customer-geography', N'CARIBBEAN', N'Caribbean', 40),
                    (N'customer-geography', N'GCC', N'GCC', 50),
                    (N'customer-geography', N'INDIA', N'India', 60),
                    (N'customer-geography', N'MAINLAND_EUROPE', N'Mainland Europe', 70),
                    (N'customer-geography', N'SOUTH_AMERICA', N'South America', 80),
                    (N'customer-geography', N'UK', N'UK', 90),
                    (N'customer-geography', N'USA', N'USA', 100),
                    (N'customer-domain', N'AUTOMOTIVE', N'Automotive', 10),
                    (N'customer-domain', N'BUSINESS_CONSULTING_SERVICES', N'Business Consulting Services', 20),
                    (N'customer-domain', N'CHARITY', N'Charity', 30),
                    (N'customer-domain', N'DIGITAL_MEDIA_AND_ADVERTISING', N'Digital Media and Advertising', 40),
                    (N'customer-domain', N'EDUCATION', N'Education', 50),
                    (N'customer-domain', N'ENERGY_AND_UTILITIES', N'Energy and Utilities', 60),
                    (N'customer-domain', N'FINANCIAL_SERVICES', N'Financial Services', 70),
                    (N'customer-domain', N'HEALTH_AND_SOCIAL_CARE', N'Health and Social Care', 80),
                    (N'customer-domain', N'HI_TECH', N'Hi-Tech', 90),
                    (N'customer-domain', N'HUMAN_RESOURCES_AND_RECRUITMENT', N'Human Resources and Recruitment', 100),
                    (N'customer-domain', N'INSURANCE', N'Insurance', 110),
                    (N'customer-domain', N'MANUFACTURING', N'Manufacturing', 120),
                    (N'customer-domain', N'PUBLISHING_AND_MEDIA', N'Publishing and Media', 130),
                    (N'customer-domain', N'REAL_ESTATE_AND_BUILDING_MANAGEMENT', N'Real Estate and Building Management', 140),
                    (N'customer-domain', N'RETAIL_AND_CONSUMER_PRODUCTS', N'Retail and Consumer Products', 150),
                    (N'customer-domain', N'SECURITY', N'Security', 160),
                    (N'customer-domain', N'TELECOM', N'Telecom', 170),
                    (N'customer-domain', N'TRANSPORTATION_AND_LOGISTICS', N'Transportation and logistics', 180),
                    (N'customer-domain', N'TRAVEL_AND_HOSPITALITY', N'Travel and Hospitality', 190),
                    (N'customer-domain', N'OTHERS', N'Others', 200),
                    (N'lead-source', N'INBOUND', N'Inbound', 10),
                    (N'lead-source', N'OUTREACH', N'Outreach', 20),
                    (N'lead-source', N'PARTNER_NETWORK', N'Partner Network', 30),
                    (N'lead-source', N'REFERRAL', N'Referral', 40),
                    (N'lead-source', N'ISV_ORG_PRODUCT_DOWNLOAD', N'ISV Org - Product Download', 50),
                    (N'lead-processing', N'P1', N'P1', 10),
                    (N'lead-processing', N'P2', N'P2', 20),
                    (N'lead-processing', N'P3', N'P3', 30),
                    (N'lead-processing', N'P4', N'P4', 40),
                    (N'lead-processing', N'LEGACY', N'Legacy', 50),
                    (N'lead-processing', N'P1_P2', N'P1/P2', 60),
                    (N'contact-relationship', N'DELIVERY_SPOC', N'Delivery SPOC', 10),
                    (N'contact-relationship', N'ACCOUNTING_SPOC', N'Accounting SPOC', 20),
                    (N'contact-relationship', N'SALES_SPOC', N'Sales SPOC', 30),
                    (N'contact-relationship', N'PURCHASE_SPOC', N'Purchase SPOC', 40),
                    (N'stakeholder-role', N'DECISION_MAKER', N'Decision maker', 10),
                    (N'stakeholder-role', N'APPROVER', N'Approver', 20),
                    (N'stakeholder-role', N'INFLUENCER', N'Influencer', 30),
                    (N'stakeholder-role', N'FINANCE', N'Finance', 40),
                    (N'stakeholder-role', N'END_USER', N'End user', 50),
                    (N'tech-stack', N'ACCELERATOR_WEBSITE_DEVELOPMENT', N'Accelerator Website Development', 10),
                    (N'tech-stack', N'ACCOUNTS', N'Accounts', 20),
                    (N'tech-stack', N'AI_ML', N'AI/ML', 30),
                    (N'tech-stack', N'ARCHITECTURE', N'Architecture', 40),
                    (N'tech-stack', N'BLOCKCHAIN', N'Blockchain', 50),
                    (N'tech-stack', N'BUSINESS_ANALYSIS_INSURANCE', N'Business Analysis (Insurance)', 60),
                    (N'tech-stack', N'BUSINESS_ANALYSIS_TECHNOLOGY_SERVICES', N'Business Analysis (Technology Services)', 70),
                    (N'tech-stack', N'DATA_VISUALIZATION', N'Data Visualization', 80),
                    (N'tech-stack', N'DATABASE_ADMIN', N'Database Admin', 90),
                    (N'tech-stack', N'DELIVERY_MANAGEMENT', N'Delivery Management', 100),
                    (N'tech-stack', N'DEVOPS', N'DevOps', 110),
                    (N'tech-stack', N'DIGITAL_MARKETING', N'Digital Marketing', 120),
                    (N'tech-stack', N'GENERAL_ADMINISTRATION', N'General Administration', 130),
                    (N'tech-stack', N'HUMAN_RESOURCES', N'Human Resources', 140),
                    (N'tech-stack', N'IBM_ISERIES', N'IBM iSeries', 150),
                    (N'tech-stack', N'IT_SUPPORT', N'IT Support', 160),
                    (N'tech-stack', N'JAVA', N'JAVA', 170),
                    (N'tech-stack', N'PROCESS_AND_CHANGE_MANAGEMENT', N'Process and Change Management', 180),
                    (N'tech-stack', N'PRODUCT_MANAGEMENT_INSURANCE', N'Product Management (Insurance)', 190),
                    (N'tech-stack', N'PURCHASE', N'Purchase', 200),
                    (N'tech-stack', N'PYTHON', N'Python', 210),
                    (N'tech-stack', N'QA_TESTING_INSURANCE', N'QA & Testing (Insurance)', 220),
                    (N'tech-stack', N'QA_TESTING_TECHNOLOGY_SERVICES', N'QA & Testing (Technology Services)', 230),
                    (N'tech-stack', N'RAPADIT', N'Rapadit', 240),
                    (N'tech-stack', N'RPA', N'RPA', 250),
                    (N'tech-stack', N'SALES', N'Sales', 260),
                    (N'project-offering', N'INDUSTRY_BANKING_FINANCIAL_SERVICES', N'Industry - Banking & Financial Services', 10),
                    (N'project-offering', N'INDUSTRY_HEALTHCARE', N'Industry - Healthcare', 20),
                    (N'project-offering', N'INDUSTRY_INSURANCE', N'Industry - Insurance', 30),
                    (N'project-offering', N'INDUSTRY_ISV_SOFTWARE', N'Industry - ISV & Software', 40),
                    (N'project-offering', N'INDUSTRY_MANUFACTURING_AND_LOGISTICS', N'Industry - Manufacturing and Logistics', 50),
                    (N'project-offering', N'INDUSTRY_RETAIL', N'Industry - Retail', 60),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_INSUREEDGE_HEALTH', N'Industry Solutions - InsureEdge - Health', 70),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_INSUREEDGE_LIFE', N'Industry Solutions - InsureEdge - Life', 80),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_INSUREEDGE_US_PRODUCT', N'Industry Solutions - InsureEdge US Product', 90),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_INTELLIGENT_DOCUMENT_PROCESSING', N'Industry Solutions - Intelligent Document Processing', 100),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_LIGHT_CRM_INITIATIVE', N'Industry Solutions - Light CRM Initiative', 110),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_NUTS_AND_BOLTS_MOBILE_APP', N'Industry Solutions - Nuts and Bolts Mobile App', 120),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_NUTS_AND_BOLTS_WEB_PORTAL', N'Industry Solutions - Nuts and Bolts Web Portal', 130),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_PHISHING_SERVICE_PLATFORM', N'Industry Solutions - Phishing Service Platform', 140),
                    (N'project-offering', N'INDUSTRY_SOLUTIONS_RAPADIT_PRODUCT_DEVELOPMENT', N'Industry Solutions - RAPADIT Product Development', 150),
                    (N'project-offering', N'TECHNOLOGY_IMPLEMENTATION_SERVICES_ADI_LOW_CODE', N'Technology Implementation Services - ADI Low Code', 160),
                    (N'project-offering', N'TECHNOLOGY_IMPLEMENTATION_SERVICES_AI_AND_AUTOMATION', N'Technology Implementation Services - AI and Automation', 170),
                    (N'project-offering', N'VALUE_ADDED_FUNCTIONAL_SERVICES_BPO', N'Value Added Functional Services - BPO', 180),
                    (N'project-service-type', N'PRODUCT_DEVELOPMENT', N'Product Development', 10),
                    (N'project-service-type', N'IMPLEMENTATION', N'Implementation', 20),
                    (N'project-service-type', N'SUPPORT_AMC', N'Support & AMC', 30),
                    (N'project-service-type', N'SERVICES', N'Services', 40),
                    (N'product-alignment', N'BROKEREDGE_ASIA', N'BrokerEdge-Asia', 10),
                    (N'product-alignment', N'BROKEREDGE_CARIB', N'BrokerEdge-CARIB', 20),
                    (N'product-alignment', N'INSURANCE_PORTAL', N'Insurance-Portal', 30),
                    (N'product-alignment', N'INSUREEDGE_GENERAL_2_0_US', N'InsureEdge-General 2.0-US', 40),
                    (N'product-alignment', N'INSUREEDGE_GENERAL_3_0_US', N'InsureEdge-General 3.0-US', 50),
                    (N'product-alignment', N'INSUREEDGE_GENERAL_CARIB', N'InsureEdge-General-CARIB', 60),
                    (N'product-alignment', N'INSUREEDGE_GENERAL_GCC', N'InsureEdge-General-GCC', 70),
                    (N'product-alignment', N'INSUREEDGE_GENERAL_US', N'InsureEdge-General-US', 80),
                    (N'project-category', N'BENCH', N'Bench', 10),
                    (N'project-category', N'CLIENT_POC', N'Client POC', 20),
                    (N'project-category', N'COE_TRAINING', N'COE Training', 30),
                    (N'project-category', N'DAMCO_ACCELERATOR', N'Damco Accelerator', 40),
                    (N'project-category', N'DAMCO_APPLICATION', N'Damco Application', 50),
                    (N'project-category', N'DAMCO_PRODUCT', N'Damco Product', 60),
                    (N'project-category', N'DELIVERY', N'Delivery', 70),
                    (N'project-category', N'TASK_BASED', N'Task Based', 80)
                ) AS d([ListCode], [Code], [Label], [SortOrder])
                WHERE NOT EXISTS (
                    SELECT 1 FROM [mdm].[LookupValue] v
                    WHERE v.[TenantId] = t.[TenantId] AND v.[ListCode] = d.[ListCode] AND v.[Code] = d.[Code]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [mdm].[LookupValue]
                WHERE [IsSystem] = 1 AND [ListCode] IN (N'customer-geography', N'customer-domain', N'lead-source', N'lead-processing', N'contact-relationship', N'stakeholder-role', N'tech-stack', N'project-offering', N'project-service-type', N'product-alignment', N'project-category');
                """);
        }
    }
}
