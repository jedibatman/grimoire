defmodule GrimoireWeb.UserLive.Settings do
  use GrimoireWeb, :live_view

  on_mount {GrimoireWeb.UserAuth, :require_sudo_mode}

  alias Grimoire.Accounts
  alias Grimoire.Localization
  alias Grimoire.OIDC

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-3xl space-y-8">
        <div class="text-center">
          <.header>
            Account Settings
            <:subtitle>Manage your confirmed email address and linked sign-in methods.</:subtitle>
          </.header>
        </div>

        <section class="space-y-4 rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <div>
            <h2 class="text-lg font-semibold">Confirmed email</h2>
            <p class="text-sm text-base-content/70">
              Magic-link sign-in is always available through your confirmed email address.
            </p>
          </div>

          <.form
            for={@email_form}
            id="email_form"
            phx-submit="update_email"
            phx-change="validate_email"
          >
            <.input
              field={@email_form[:email]}
              type="email"
              label="Email"
              autocomplete="username"
              spellcheck="false"
              required
            />
            <.button variant="primary" phx-disable-with="Changing...">Change Email</.button>
          </.form>
        </section>

        <section class="space-y-4 rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <div>
            <h2 class="text-lg font-semibold">Display locale</h2>
            <p class="text-sm text-base-content/70">
              Dates and source currency displays follow this locale across the browser, API, and account emails.
            </p>
          </div>

          <.form
            for={@locale_form}
            id="locale_form"
            phx-submit="update_locale"
            phx-change="validate_locale"
          >
            <.input
              field={@locale_form[:preferred_locale]}
              type="select"
              label="Locale"
              options={locale_options()}
            />
            <.button variant="primary" phx-disable-with="Saving...">Save locale</.button>
          </.form>
        </section>

        <section class="space-y-4 rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <div>
            <h2 class="text-lg font-semibold">Linked identities</h2>
            <p class="text-sm text-base-content/70">
              Link external OpenID Connect providers to sign in with the same internal account.
            </p>
          </div>

          <div
            :if={@linked_identities == []}
            class="rounded-xl border border-dashed border-base-300 p-4 text-sm text-base-content/70"
          >
            No external identities are linked yet.
          </div>

          <div
            :for={identity <- @linked_identities}
            class="flex flex-col gap-3 rounded-xl border border-base-300 p-4 md:flex-row md:items-center md:justify-between"
          >
            <div>
              <p class="font-medium">{provider_label(@providers, identity.provider)}</p>
              <p class="text-sm text-base-content/70">{identity.email || identity.subject}</p>
              <p class="text-xs text-base-content/50">
                Last used {format_last_used_at(identity.last_used_at, @current_locale)}
              </p>
            </div>

            <form action={~p"/users/settings/identities/#{identity.provider}"} method="post">
              <input type="hidden" name="_method" value="delete" />
              <input type="hidden" name="_csrf_token" value={Phoenix.Controller.get_csrf_token()} />
              <button class="btn btn-error btn-soft" data-confirm="Unlink this identity?">
                Unlink
              </button>
            </form>
          </div>

          <div class="space-y-3 pt-2">
            <h3 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/50">
              Available providers
            </h3>

            <div
              :for={provider <- unlinked_providers(@providers, @linked_identities)}
              class="flex flex-col gap-3 rounded-xl border border-base-300 p-4 md:flex-row md:items-center md:justify-between"
            >
              <div>
                <p class="font-medium">{provider.label}</p>
                <p class="text-sm text-base-content/70">
                  Link this identity provider to your existing account.
                </p>
              </div>

              <form action={~p"/users/settings/identities/#{provider.slug}/link"} method="post">
                <input type="hidden" name="_csrf_token" value={Phoenix.Controller.get_csrf_token()} />
                <button class="btn btn-primary btn-soft">Link provider</button>
              </form>
            </div>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(%{"token" => token}, _session, socket) do
    socket =
      case Accounts.update_user_email(socket.assigns.current_scope.user, token) do
        {:ok, _user} ->
          put_flash(socket, :info, "Email changed successfully.")

        {:error, _} ->
          put_flash(socket, :error, "Email change link is invalid or it has expired.")
      end

    {:ok, push_navigate(socket, to: ~p"/users/settings")}
  end

  def mount(_params, _session, socket) do
    user = socket.assigns.current_scope.user
    email_changeset = Accounts.change_user_email(user, %{}, validate_unique: false)

    locale_changeset =
      Accounts.change_user_locale(user, %{
        preferred_locale: locale_value(user, socket.assigns.current_locale)
      })

    socket =
      socket
      |> assign(:current_email, user.email)
      |> assign(:email_form, to_form(email_changeset))
      |> assign(:locale_form, to_form(locale_changeset))
      |> assign(:providers, OIDC.providers())
      |> assign(
        :linked_identities,
        Accounts.list_external_identities(socket.assigns.current_scope)
      )

    {:ok, socket}
  end

  @impl true
  def handle_event("validate_email", params, socket) do
    %{"user" => user_params} = params

    email_form =
      socket.assigns.current_scope.user
      |> Accounts.change_user_email(user_params, validate_unique: false)
      |> Map.put(:action, :validate)
      |> to_form()

    {:noreply, assign(socket, email_form: email_form)}
  end

  def handle_event("update_email", params, socket) do
    %{"user" => user_params} = params
    user = socket.assigns.current_scope.user
    true = Accounts.sudo_mode?(user)

    case Accounts.change_user_email(user, user_params) do
      %{valid?: true} = changeset ->
        Accounts.deliver_user_update_email_instructions(
          Ecto.Changeset.apply_action!(changeset, :insert),
          user.email,
          &url(~p"/users/settings/confirm-email/#{&1}")
        )

        info = "A link to confirm your email change has been sent to the new address."
        {:noreply, socket |> put_flash(:info, info)}

      changeset ->
        {:noreply, assign(socket, :email_form, to_form(changeset, action: :insert))}
    end
  end

  def handle_event("update_locale", %{"user" => user_params}, socket) do
    case Accounts.update_user_locale(socket.assigns.current_scope.user, user_params) do
      {:ok, user} ->
        locale = user.preferred_locale || Localization.default_locale()

        {:noreply,
         socket
         |> assign(:current_scope, %{socket.assigns.current_scope | user: user})
         |> assign(:current_locale, locale)
         |> assign(:locale, locale)
         |> assign(
           :locale_form,
           to_form(Accounts.change_user_locale(user, %{preferred_locale: locale}))
         )
         |> put_flash(:info, "Locale updated successfully.")}

      {:error, changeset} ->
        {:noreply, assign(socket, :locale_form, to_form(changeset, action: :insert))}
    end
  end

  def handle_event("validate_locale", %{"user" => user_params}, socket) do
    locale_form =
      socket.assigns.current_scope.user
      |> Accounts.change_user_locale(user_params)
      |> Map.put(:action, :validate)
      |> to_form()

    {:noreply, assign(socket, :locale_form, locale_form)}
  end

  defp provider_label(providers, provider_slug) do
    case Enum.find(providers, &(&1.slug == provider_slug)) do
      nil -> provider_slug
      provider -> provider.label
    end
  end

  defp unlinked_providers(providers, linked_identities) do
    linked_slugs = MapSet.new(Enum.map(linked_identities, & &1.provider))
    Enum.reject(providers, &MapSet.member?(linked_slugs, &1.slug))
  end

  defp format_last_used_at(%DateTime{} = datetime, locale),
    do: Localization.format_datetime(datetime, locale)

  defp format_last_used_at(_datetime, _locale), do: "recently"

  defp locale_options do
    [
      {"English (United States)", "en-US"},
      {"English (United Kingdom)", "en-GB"}
    ]
  end

  defp locale_value(%{preferred_locale: preferred_locale}, _current_locale)
       when is_binary(preferred_locale),
       do: preferred_locale

  defp locale_value(_user, current_locale) when is_binary(current_locale), do: current_locale
  defp locale_value(_user, _current_locale), do: Localization.default_locale()
end
