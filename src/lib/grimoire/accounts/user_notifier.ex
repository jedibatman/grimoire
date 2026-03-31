defmodule Grimoire.Accounts.UserNotifier do
  @moduledoc """
  Delivers transactional account emails for authentication and profile changes.
  """

  import Swoosh.Email

  alias Grimoire.Accounts.User
  alias Grimoire.Localization
  alias Grimoire.Mailer
  alias GrimoireWeb.Gettext, as: WebGettext

  # Delivers the email using the application mailer.
  defp deliver(%User{} = user, subject, body) do
    with_user_locale(user, fn ->
      email =
        new()
        |> to(user.email)
        |> from({"Grimoire", "contact@example.com"})
        |> subject(subject)
        |> text_body(body)

      with {:ok, _metadata} <- Mailer.deliver(email) do
        {:ok, email}
      end
    end)
  end

  @doc """
  Deliver instructions to update a user email.
  """
  def deliver_update_email_instructions(user, url) do
    deliver(user, "Update email instructions", """

    ==============================

    Hi #{user.email},

    You can change your email by visiting the URL below:

    #{url}

    If you didn't request this change, please ignore this.

    ==============================
    """)
  end

  @doc """
  Deliver instructions to log in with a magic link.
  """
  def deliver_login_instructions(user, url) do
    case user do
      %User{confirmed_at: nil} -> deliver_confirmation_instructions(user, url)
      _ -> deliver_magic_link_instructions(user, url)
    end
  end

  @doc """
  Deliver instructions to approve linking an external identity to an existing account.
  """
  def deliver_external_identity_link_instructions(user, provider_label, url) do
    deliver(user, "Confirm external sign-in", """

    ==============================

    Hi #{user.email},

    Someone tried to sign into Grimoire with #{provider_label} using your email address.

    If that was you, confirm the link by visiting the URL below:

    #{url}

    This will attach #{provider_label} to your existing Grimoire account and sign you in.

    If you did not request this, you can ignore this email.

    ==============================
    """)
  end

  defp deliver_magic_link_instructions(user, url) do
    deliver(user, "Your Grimoire sign-in link", """

    ==============================

    Hi #{user.email},

    You can access your Grimoire account by visiting the URL below:

    #{url}

    If you didn't request this email, please ignore this.

    ==============================
    """)
  end

  defp deliver_confirmation_instructions(user, url) do
    deliver(user, "Confirm your Grimoire account", """

    ==============================

    Hi #{user.email},

    Your Grimoire account is ready. Confirm it by visiting the URL below:

    #{url}

    If you didn't create an account with us, please ignore this.

    ==============================
    """)
  end

  defp with_user_locale(%User{} = user, fun) when is_function(fun, 0) do
    locale = Localization.normalize_locale(user.preferred_locale) || Localization.default_locale()

    Gettext.with_locale(WebGettext, language_locale(locale), fun)
  end

  defp language_locale(locale) when is_binary(locale) do
    locale
    |> String.split("-")
    |> List.first()
    |> case do
      nil -> "en"
      language -> language
    end
  end
end
