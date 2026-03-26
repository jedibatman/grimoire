defmodule GrimoireWeb.UserLive.Login do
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
              Sign in without splitting identity across multiple systems.
            </h1>
            <p class="max-w-xl text-lg leading-8 text-base-content/70">
              Start with Grimoire’s email-based login, then attach external OpenID Connect
              providers to the same internal account when you need interoperability.
            </p>
          </div>

          <dl class="grid gap-4 sm:grid-cols-2">
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Local first
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                Magic links are the default sign-in path, so Grimoire can stand on its own as an
                identity provider.
              </dd>
            </div>
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Interop ready
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                External OIDC providers can be linked later without changing the canonical user and
                authorization model.
              </dd>
            </div>
          </dl>
        </section>

        <section class="rounded-[2rem] border border-base-300/70 bg-base-100/90 p-8 shadow-2xl shadow-amber-950/10 backdrop-blur">
          <div class="space-y-5">
            <div class="text-center">
              <.header>
                <p>Log in</p>
                <:subtitle>
                  <%= if @current_scope do %>
                    You need to reauthenticate to perform sensitive actions on your account.
                  <% else %>
                    Don't have an account? <.link
                      navigate={~p"/users/register"}
                      class="font-semibold text-primary hover:underline"
                      phx-no-format
                    >Sign up</.link> for an account now.
                  <% end %>
                </:subtitle>
              </.header>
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
                readonly={!!@current_scope}
                field={f[:email]}
                type="email"
                label="Email"
                autocomplete="username"
                spellcheck="false"
                required
                phx-mounted={JS.focus()}
              />
              <.button class="btn btn-primary mt-4 w-full">
                Log in with email <span aria-hidden="true">→</span>
              </.button>
            </.form>

            <div :if={@providers != []} class="space-y-3">
              <div class="divider">or</div>

              <div class="space-y-2">
                <p class="text-sm font-medium text-base-content/70">
                  Use an external identity provider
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
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    email =
      Phoenix.Flash.get(socket.assigns.flash, :email) ||
        get_in(socket.assigns, [:current_scope, Access.key(:user), Access.key(:email)])

    form = to_form(%{"email" => email}, as: "user")

    {:ok, assign(socket, form: form, providers: OIDC.providers())}
  end

  @impl true
  def handle_event("submit_magic", %{"user" => %{"email" => email}}, socket) do
    if user = Accounts.get_user_by_email(email) do
      Accounts.deliver_login_instructions(
        user,
        &url(~p"/users/log-in/#{&1}")
      )
    end

    info =
      "If your email is in our system, you will receive instructions for logging in shortly."

    {:noreply,
     socket
     |> put_flash(:info, info)
     |> push_navigate(to: ~p"/users/log-in")}
  end

  defp local_mail_adapter? do
    Application.get_env(:grimoire, Grimoire.Mailer)[:adapter] == Swoosh.Adapters.Local
  end
end
