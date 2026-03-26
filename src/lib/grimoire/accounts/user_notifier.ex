defmodule Grimoire.Accounts.UserNotifier do
  @moduledoc """
  Delivers transactional account emails for authentication and profile changes.
  """

  import Swoosh.Email

  alias Grimoire.Accounts.User
  alias Grimoire.Mailer

  # Delivers the email using the application mailer.
  defp deliver(recipient, subject, body) do
    email =
      new()
      |> to(recipient)
      |> from({"Grimoire", "contact@example.com"})
      |> subject(subject)
      |> text_body(body)

    with {:ok, _metadata} <- Mailer.deliver(email) do
      {:ok, email}
    end
  end

  @doc """
  Deliver instructions to update a user email.
  """
  def deliver_update_email_instructions(user, url) do
    deliver(user.email, "Update email instructions", """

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
    deliver(user.email, "Confirm external sign-in", """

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
    deliver(user.email, "Your Grimoire sign-in link", """

    ==============================

    Hi #{user.email},

    You can access your Grimoire account by visiting the URL below:

    #{url}

    If you didn't request this email, please ignore this.

    ==============================
    """)
  end

  defp deliver_confirmation_instructions(user, url) do
    deliver(user.email, "Confirm your Grimoire account", """

    ==============================

    Hi #{user.email},

    Your Grimoire account is ready. Confirm it by visiting the URL below:

    #{url}

    If you didn't create an account with us, please ignore this.

    ==============================
    """)
  end
end
