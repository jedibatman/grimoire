defmodule GrimoireWeb.UserLive.Login do
  @moduledoc """
  Unified browser entrypoint for native magic-link access and anonymous external OIDC sign-in.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Accounts
  alias Grimoire.OIDC

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="grid gap-10 lg:min-h-[calc(100vh-10rem)] lg:grid-cols-[minmax(0,1fr)_30rem] lg:items-center">
        <section class="space-y-6 lg:max-w-2xl">
          <div class="space-y-3">
            <p class="text-sm font-semibold uppercase tracking-[0.28em] text-amber-800/65 dark:text-amber-200/65">
              Access
            </p>
            <h1 class="font-serif text-4xl leading-tight text-amber-950 dark:text-base-content sm:text-5xl">
              Use one account whether you start with email or an external identity provider.
            </h1>
            <p class="max-w-xl text-lg leading-8 text-base-content/70">
              Grimoire keeps one canonical internal user. You can access it with a native magic
              link or seed it from a supported OpenID Connect provider without treating Grimoire as
              an external provider to itself.
            </p>
          </div>

          <dl class="grid gap-4 sm:grid-cols-2">
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                One entry flow
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                The same email entry point handles both first-time access and returning sign-in.
              </dd>
            </div>
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                External ready
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                Third-party providers can create or attach to the same internal account without
                changing the authorization model.
              </dd>
            </div>
          </dl>
        </section>

        <section class="rounded-[2rem] border border-base-300/70 bg-base-100/90 p-8 shadow-2xl shadow-amber-950/10 backdrop-blur">
          <div class="space-y-5">
            <div class="text-center">
              <.header>
                <p>{@heading}</p>
                <:subtitle>
                  <%= if @authorize_continue? do %>
                    Sign in to continue the OpenID Connect authorization flow.
                  <% else %>
                    Enter your email to receive a magic link, or choose one of the configured
                    external providers below.
                  <% end %>
                </:subtitle>
              </.header>
            </div>

            <div
              :if={@reauthentication? and not @authorize_continue?}
              class="alert alert-info shadow-sm"
            >
              <.icon name="hero-shield-check" class="size-6 shrink-0" />
              <div>
                <p>You are already signed in.</p>
                <p>Use a fresh magic link if you need to reauthenticate for a sensitive action.</p>
              </div>
            </div>

            <div :if={local_mail_adapter?()} class="alert alert-info shadow-sm">
              <.icon name="hero-information-circle" class="size-6 shrink-0" />
              <div>
                <p>You are running the local mail adapter.</p>
                <p>
                  To see sent emails, visit <.link href="/dev/mailbox" class="underline">the mailbox page</.link>.
                </p>
              </div>
            </div>

            <.form
              :let={f}
              for={@form}
              id="login_form_magic"
              action={~p"/users/log-in"}
              phx-submit="submit_magic"
            >
              <.input
                readonly={@reauthentication?}
                field={f[:email]}
                type="email"
                label="Email"
                autocomplete="username"
                spellcheck="false"
                required
                phx-mounted={JS.focus()}
              />
              <.button class="btn btn-primary mt-4 w-full">
                Email me a magic link <span aria-hidden="true">→</span>
              </.button>
            </.form>

            <div :if={@show_external_providers?} class="space-y-3">
              <div class="divider">or</div>

              <div class="space-y-2">
                <p class="text-sm font-medium text-base-content/70">
                  Sign in with an external identity provider
                </p>

                <.link
                  :for={provider <- @providers}
                  href={~p"/auth/#{provider.slug}"}
                  class="btn btn-soft w-full justify-between"
                >
                  <span>{provider.label}</span>
                  <span aria-hidden="true">→</span>
                </.link>
              </div>
            </div>

            <p :if={@show_external_providers?} class="text-sm leading-6 text-base-content/60">
              If a provider returns a verified email that already belongs to a Grimoire account,
              you will receive an email to approve linking and finish sign-in.
            </p>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(params, _session, socket) do
    email =
      Phoenix.Flash.get(socket.assigns.flash, :email) ||
        get_in(socket.assigns, [:current_scope, Access.key(:user), Access.key(:email)])

    providers = OIDC.providers()
    reauthentication? = not is_nil(get_in(socket.assigns, [:current_scope, Access.key(:user)]))
    authorize_continue? = params["continue"] == "authorize"

    heading =
      cond do
        authorize_continue? -> "Continue authorization"
        reauthentication? -> "Reauthenticate"
        true -> "Sign in or create your account"
      end

    {:ok,
     assign(socket,
       authorize_continue?: authorize_continue?,
       form: to_form(%{"email" => email}, as: "user"),
       heading: heading,
       providers: providers,
       reauthentication?: reauthentication?,
       show_external_providers?: not reauthentication? and providers != []
     )}
  end

  @impl true
  def handle_event("submit_magic", %{"user" => %{"email" => email}}, socket) do
    case Accounts.request_magic_link_access(email, &url(~p"/users/log-in/#{&1}")) do
      {:ok, _user} ->
        {:noreply,
         socket
         |> put_flash(
           :info,
           "Check your email for a Grimoire sign-in link. The same flow works for both new and existing accounts."
         )
         |> push_navigate(to: ~p"/users/log-in")}

      {:error, _reason} ->
        {:noreply,
         socket
         |> put_flash(:error, "Enter a valid email address to continue.")
         |> assign(form: to_form(%{"email" => email}, as: "user"))}
    end
  end

  defp local_mail_adapter? do
    Application.get_env(:grimoire, Grimoire.Mailer)[:adapter] == Swoosh.Adapters.Local
  end
end
