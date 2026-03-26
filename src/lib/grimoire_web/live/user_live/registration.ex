defmodule GrimoireWeb.UserLive.Registration do
  use GrimoireWeb, :live_view

  alias Grimoire.Accounts
  alias Grimoire.Accounts.User

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="grid gap-10 lg:min-h-[calc(100vh-10rem)] lg:grid-cols-[minmax(0,1fr)_30rem] lg:items-center">
        <section class="space-y-6 lg:max-w-2xl">
          <div class="space-y-3">
            <p class="text-sm font-semibold uppercase tracking-[0.28em] text-amber-800/65 dark:text-amber-200/65">
              New account
            </p>
            <h1 class="font-serif text-4xl leading-tight text-amber-950 dark:text-base-content sm:text-5xl">
              Create a collection account that can grow into your identity hub.
            </h1>
            <p class="max-w-xl text-lg leading-8 text-base-content/70">
              Registration starts with a confirmed email address. After that you can manage cards,
              issue OAuth credentials, and link external providers without changing who owns the
              collection.
            </p>
          </div>

          <dl class="grid gap-4 sm:grid-cols-2">
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Ownership
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                Every card record stays tied to the internal Grimoire user, not to an upstream
                provider claim.
              </dd>
            </div>
            <div class="rounded-3xl border border-base-300/70 bg-base-100/80 p-5 shadow-sm">
              <dt class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                API access
              </dt>
              <dd class="mt-3 text-sm leading-7 text-base-content/70">
                The same account can later authorize Swagger UI and other PKCE clients through
                Grimoire’s built-in OIDC provider.
              </dd>
            </div>
          </dl>
        </section>

        <section class="rounded-[2rem] border border-base-300/70 bg-base-100/90 p-8 shadow-2xl shadow-amber-950/10 backdrop-blur">
          <div class="text-center">
            <.header>
              Register for an account
              <:subtitle>
                Already registered?
                <.link navigate={~p"/users/log-in"} class="font-semibold text-primary hover:underline">
                  Log in
                </.link>
                to your account now.
              </:subtitle>
            </.header>
          </div>

          <.form for={@form} id="registration_form" phx-submit="save" phx-change="validate">
            <.input
              field={@form[:email]}
              type="email"
              label="Email"
              autocomplete="username"
              spellcheck="false"
              required
              phx-mounted={JS.focus()}
            />

            <.button phx-disable-with="Creating account..." class="btn btn-primary mt-4 w-full">
              Create an account
            </.button>
          </.form>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, %{assigns: %{current_scope: %{user: user}}} = socket)
      when not is_nil(user) do
    {:ok, redirect(socket, to: GrimoireWeb.UserAuth.signed_in_path(socket))}
  end

  def mount(_params, _session, socket) do
    changeset = Accounts.change_user_email(%User{}, %{}, validate_unique: false)

    {:ok, assign_form(socket, changeset), temporary_assigns: [form: nil]}
  end

  @impl true
  def handle_event("save", %{"user" => user_params}, socket) do
    case Accounts.register_user(user_params) do
      {:ok, user} ->
        {:ok, _} =
          Accounts.deliver_login_instructions(
            user,
            &url(~p"/users/log-in/#{&1}")
          )

        {:noreply,
         socket
         |> put_flash(
           :info,
           "An email was sent to #{user.email}, please access it to confirm your account."
         )
         |> push_navigate(to: ~p"/users/log-in")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign_form(socket, changeset)}
    end
  end

  def handle_event("validate", %{"user" => user_params}, socket) do
    changeset = Accounts.change_user_email(%User{}, user_params, validate_unique: false)
    {:noreply, assign_form(socket, Map.put(changeset, :action, :validate))}
  end

  defp assign_form(socket, %Ecto.Changeset{} = changeset) do
    form = to_form(changeset, as: "user")
    assign(socket, form: form)
  end
end
