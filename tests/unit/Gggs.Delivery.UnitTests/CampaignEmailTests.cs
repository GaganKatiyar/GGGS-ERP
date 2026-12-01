using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Crm.Application;
using Gggs.Modules.Crm.Domain;
using Shouldly;

namespace Gggs.Delivery.UnitTests;

public sealed class CampaignEmailTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    private static MessageDraft Draft(MessageTiming timing = MessageTiming.Now, DateTime? sendAt = null, string? body = "<p>Hi {{FirstName}}</p>")
        => new(Guid.NewGuid(), null, "{{FirstName}}, an offer", "20% off", body, timing, sendAt, 300, new TimeOnly(10, 0));

    [Fact]
    public void Email_html_keeps_only_the_safe_parts()
    {
        string clean = EmailHtml.Clean("<p onclick=\"x()\" style=\"color:red\">Hi <b>there</b><script>alert(1)</script></p><a href=\"javascript:alert(1)\">bad</a> <a href='https://gggs.example/a?b=1&c=2' class=\"btn big\">Book</a><img src=\"https://gggs.example/i.png\" onerror=\"x()\"><iframe src=\"https://x\"></iframe><!-- note -->1 < 2 & 3");
        clean.ShouldBe("<p>Hi <b>there</b></p><a>bad</a> <a href=\"https://gggs.example/a?b=1&amp;c=2\" class=\"btn\">Book</a><img src=\"https://gggs.example/i.png\" alt=\"\">1 &lt; 2 &amp; 3");
        EmailHtml.Clean(clean).ShouldBe(clean);
    }

    [Fact]
    public void Email_html_gives_links_text_and_fields()
    {
        const string html = "<p>Hi {{FirstName}},</p><ul><li>One</li></ul><p><a href=\"https://gggs.example/a?b=1&amp;c=2\" class=\"btn\">Book a call</a> or <a href=\"mailto:s@gggs.example\">mail</a></p>";
        EmailHtml.Links(html).ShouldBe(["https://gggs.example/a?b=1&c=2", "mailto:s@gggs.example"]);
        EmailHtml.Text(html).ShouldBe("Hi {{FirstName}},\n• One\n\nBook a call (https://gggs.example/a?b=1&c=2) or mail (mailto:s@gggs.example)");
        EmailHtml.FieldsIn("{{FirstName}} and {{ company }}").ShouldBe(["FirstName", "company"], ignoreOrder: true);
        EmailHtml.Merge("Hi {{FirstName}} {{Nope}}", field => field == "FirstName" ? "<Ana>" : null, html: true).ShouldBe("Hi &lt;Ana&gt; {{Nope}}");
    }

    [Fact]
    public void A_campaign_says_what_it_still_needs_and_starts_only_when_complete()
    {
        CrmCampaignMessage message = CrmCampaignMessage.For(Guid.NewGuid());
        message.Missing.ShouldBe(["who it goes to", "a subject", "the email itself"]);
        Should.Throw<DomainRuleException>(() => message.Start(Now, null));

        message.Edit(Draft(body: "<p><br></p>"));
        message.Missing.ShouldBe(["the email itself"]);

        message.Edit(Draft());
        message.Start(Now, null);
        message.State.ShouldBe(SendState.Sending);
        Should.Throw<DomainRuleException>(() => message.Edit(Draft())).Message.ShouldContain("Duplicate it");
    }

    [Fact]
    public void A_send_at_a_later_time_waits_and_can_be_taken_back()
    {
        CrmCampaignMessage message = CrmCampaignMessage.For(Guid.NewGuid());
        message.Edit(Draft(MessageTiming.At));
        message.Missing.ShouldBe(["the date and time to send"]);

        message.Edit(Draft(MessageTiming.At, Now.AddHours(2)));
        message.Start(Now, null);
        message.State.ShouldBe(SendState.Scheduled);
        message.BeginIfDue(Now.AddHours(1)).ShouldBeFalse();
        message.CancelSchedule();
        message.State.ShouldBe(SendState.Draft);

        message.Start(Now, null);
        message.BeginIfDue(Now.AddHours(2)).ShouldBeTrue();
        message.State.ShouldBe(SendState.Sending);
    }

    [Fact]
    public void A_sending_campaign_pauses_resumes_finishes_and_reopens_for_failed_emails()
    {
        CrmCampaignMessage message = CrmCampaignMessage.For(Guid.NewGuid());
        message.Edit(Draft());
        message.Start(Now, null);
        message.Pause();
        Should.Throw<DomainRuleException>(() => message.Pause());
        message.Resume();
        message.Finish(Now);
        message.State.ShouldBe(SendState.Sent);
        message.Reopen();
        message.State.ShouldBe(SendState.Sending);
        message.Stop(Now);
        message.State.ShouldBe(SendState.Stopped);
        message.CopyFor(Guid.NewGuid()).State.ShouldBe(SendState.Draft);
    }

    [Fact]
    public void A_recipient_on_the_suppression_list_is_skipped_with_the_reason()
    {
        List<CrmSuppression> suppressed = [CrmSuppression.Create("competitor.example", "Competitor domain"), CrmSuppression.Create("sam@pixel.example", CrmSuppression.Unsubscribed)];
        string? reason = AudienceResolver.BlockedBy(suppressed, "anyone@competitor.example");
        reason.ShouldBe("On the suppression list (competitor domain)");
        AudienceResolver.BlockedBy(suppressed, "ana@meridian.example").ShouldBeNull();
        suppressed[1].IsPermanent.ShouldBeTrue();
        suppressed[0].IsPermanent.ShouldBeFalse();

        CrmCampaignRecipient skipped = CrmCampaignRecipient.Create(Guid.NewGuid(), " Anyone@Competitor.example ", "Any", null, null, null, null, reason);
        skipped.Status.ShouldBe(RecipientStatus.Skipped);
        skipped.Email.ShouldBe("anyone@competitor.example");
        CrmCampaignRecipient waiting = CrmCampaignRecipient.Create(Guid.NewGuid(), "ana@meridian.example", "Ana", "Iyer", "Meridian", null, null, null);
        waiting.Status.ShouldBe(RecipientStatus.Waiting);
        waiting.Token.Length.ShouldBe(32);
        waiting.Token.ShouldNotBe(skipped.Token);
    }

    [Fact]
    public void Each_person_gets_their_own_details_tracked_links_and_an_unsubscribe_footer()
    {
        CrmCampaignMessage message = CrmCampaignMessage.For(Guid.NewGuid());
        message.Edit(Draft(body: "<p>Hi {{FirstName}} at {{Company}}</p><p><a href=\"https://gggs.example/offer\" class=\"btn\">Book</a> <a href=\"mailto:s@gggs.example\">mail</a></p>"));
        CrmCampaignRecipient ana = CrmCampaignRecipient.Create(message.CampaignId, "ana@meridian.example", "Ana", null, null, null, null, null);
        var email = CampaignEmailRenderer.ForRecipient(message, ana, new RenderContext("https://app.gggs.example", "gggs", "GGGS Technologies, Kannauj", "GGGS"));

        email.To.ShouldBe("ana@meridian.example");
        email.Subject.ShouldBe("Ana, an offer");
        email.HtmlBody.ShouldContain("Hi Ana at your company");
        email.HtmlBody.ShouldContain($"href=\"https://app.gggs.example/api/v1/m/c/gggs/{ana.Token}/0\" style=");
        email.HtmlBody.ShouldContain("href=\"mailto:s@gggs.example\"");
        email.HtmlBody.ShouldContain($"https://app.gggs.example/api/v1/m/u/gggs/{ana.Token}");
        email.HtmlBody.ShouldContain($"https://app.gggs.example/api/v1/m/o/gggs/{ana.Token}");
        email.HtmlBody.ShouldContain("GGGS Technologies, Kannauj");
        email.TextBody.ShouldContain("Unsubscribe: https://app.gggs.example/api/v1/m/u/gggs/");
        email.HtmlBody.ShouldNotContain("https://gggs.example/offer");
    }

    [Fact]
    public void Added_people_need_a_valid_email_and_names_split_into_first_and_last()
    {
        Should.Throw<DomainRuleException>(() => CrmAudiencePerson.Create(Guid.NewGuid(), "not an email", null, null, null, null, AudiencePersonSource.Manual));
        CrmAudiencePerson.Create(Guid.NewGuid(), " Neha@Lumen.example ", "Neha", null, null, null, AudiencePersonSource.File).Email.ShouldBe("neha@lumen.example");
        AudienceResolver.SplitName("Ananya  Iyer Rao").ShouldBe(("Ananya", "Iyer Rao"));
        AudienceResolver.SplitName("Ananya").ShouldBe(("Ananya", null));
        AudienceResolver.SplitName(" ").ShouldBe((null, null));
    }

    [Fact]
    public void The_people_file_preview_guesses_columns()
    {
        ImportPreview preview = CampaignSendingService.PeoplePreview("Name,E-mail,Org,Mobile\nNeha Gupta,neha@lumen.example,Lumen Labs,98100\n");
        preview.Rows.ShouldBe(1);
        preview.Columns.Select(column => column.Field).ShouldBe(["fullName", "email", "company", null]);
        preview.Columns[1].Sample.ShouldBe("neha@lumen.example");
    }

    [Fact]
    public void Marketing_settings_keep_the_daily_limit_sensible()
    {
        CrmMarketingSettings settings = CrmMarketingSettings.Default();
        settings.DailyLimit.ShouldBe(1000);
        Should.Throw<DomainRuleException>(() => settings.Update(null, 0));
        settings.Update("  GGGS, Kannauj ", 500);
        settings.FooterAddress.ShouldBe("GGGS, Kannauj");
    }
}
