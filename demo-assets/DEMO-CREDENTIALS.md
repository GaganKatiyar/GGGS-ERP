# Demo sign-in accounts

This file lists **who** you can sign in as in the demo organisation. It deliberately contains **no
passwords**. Passwords are held by the operator in a private file that is never committed:

```
.local/demo/credentials.json        (git-ignored; override the path with GGGS_DEMO_CREDENTIALS)
```

The seed creates that file with random 16-character passwords the first time it runs. To choose your
own, edit the passwords there (at least 12 characters) and reset the demo (see README). Share a
password with a prospect only for the session you run with them, and reset afterwards.

## Organisation

| Field | Value |
|---|---|
| Organisation code | `demo001` |
| Organisation | Demo Technologies Pvt. Ltd. |
| Sign-in page | `http://localhost:4200/sign-in` (local workstation) |

All addresses use the reserved `demotech.example` domain, so no email can ever reach a real person.

## Personas

Each account is linked to the employee it acts as, so self-service, team views and the approvals
inbox show that person's own work. Roles are the organisation's standard roles, plus three custom roles
built from permissions as the role editor would: Demo Administrator, Sales Manager (Delivery Manager
plus sales bookings and every CRM and Marketing permission except CRM settings) and Billing Approver (approve billing
and sales bookings).

| Persona | Sign in as | Acts as | Roles | Good for showing |
|---|---|---|---|---|
| Demo Administrator | `priya.menon@demotech.example` | Priya Menon, HR | Demo Administrator (custom), Payroll Administrator, Employee | Every module, settings and audit log as read-only administration |
| HR Manager | `kavya.reddy@demotech.example` | Kavya Reddy, People Partner | HR Administrator, Employee | Employees, org chart, attendance, leave, onboarding, exits |
| Finance Manager | `kavita.sharma@demotech.example` | Kavita Sharma, Head of Finance | Finance, Payroll Administrator, Billing Approver (custom), Employee | Payroll, invoicing, project financials, expenses, compliance |
| Sales Manager | `rahul.verma@demotech.example` | Rahul Verma, Revenue Operations | Sales Manager (custom), Employee | CRM leads, pipeline, deals, proposals; Marketing campaigns, audiences, sequences; sales bookings, customers, contracts |
| Delivery & Project Manager | `vikram.shah@demotech.example` | Vikram Shah, Head of Cloud & Infrastructure | Delivery Manager, Project Manager, Resource Manager, Employee | Projects, milestones, resources, utilization, billing raised from work |
| Recruiter | `sneha.kapoor@demotech.example` | Sneha Kapoor, Talent Partner | Recruiter, Employee | Requirements, candidates, interviews, offers, analytics |
| IT & Asset Administrator | `deepak.joshi@demotech.example` | Deepak Joshi, Technology Operations | IT Administrator, Asset Administrator, Employee | IT equipment and admin inventory, helpdesk |
| Executive (read-only) | `anita.rao@demotech.example` | Anita Rao, Executive Vice President | Executive, Employee | Executive dashboard and analytics across the company |
| Employee | `meera.iyer@demotech.example` | Meera Iyer, Engineer | Employee | Self-service: profile, attendance, leave, payslips, goals |

The organisation also has an **operator** account (`operator@demotech.example`) holding the full Tenant
Administrator role. It is for the operator's maintenance only. Never share it in a demo.

## What the Demo Administrator cannot do

The custom **Demo Administrator** role is the Tenant Administrator role without these permissions,
so a demo audience cannot change access or security:

- manage, invite or lock users (`admin.user.manage`, `admin.user.invite`, `admin.user.lock`)
- change roles (`admin.role.manage`)
- change organisation settings or custom fields (`admin.setting.manage`, `admin.custom-field.manage`)
- configure single sign-on (`admin.identity-provider.manage`)
- configure integrations and their secrets (`datahub.integration.manage`)
- export the audit log or handle privacy requests (`audit.log.export`, `audit.privacy-request.manage`)

No persona, including the operator, can switch the DEMO ENVIRONMENT banner off from inside the
application. The settings API refuses that setting for every organisation.
