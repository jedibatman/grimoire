defmodule GrimoireWeb.Router do
  use GrimoireWeb, :router

  import GrimoireWeb.UserAuth

  alias GrimoireWeb.Plugs.{AssignBorutaUser, AssignCurrentLocale, FetchApiActor}

  pipeline :browser do
    plug :accepts, ["html"]
    plug :fetch_session
    plug :fetch_live_flash
    plug :put_root_layout, html: {GrimoireWeb.Layouts, :root}
    plug :protect_from_forgery
    plug :put_secure_browser_headers
    plug :fetch_current_scope_for_user
    plug AssignCurrentLocale
  end

  pipeline :api do
    plug :accepts, ["json"]
    plug OpenApiSpex.Plug.PutApiSpec, module: GrimoireWeb.ApiSpec
  end

  pipeline :api_access_token do
    plug FetchApiActor
    plug AssignCurrentLocale
  end

  pipeline :boruta_browser do
    plug AssignBorutaUser
  end

  scope "/", GrimoireWeb do
    pipe_through :browser

    get "/", PageController, :home
    get "/auth/:provider", OIDCController, :request
    get "/auth/:provider/callback", OIDCController, :callback
    get "/users/external-identities/confirm/:token", OIDCController, :confirm_link
  end

  scope "/" do
    pipe_through :browser

    get "/api/docs", OpenApiSpex.Plug.SwaggerUI,
      path: "/api/openapi",
      oauth: %{
        clientId: Application.compile_env!(:grimoire, :oidc_self_client_id),
        usePkceWithAuthorizationCodeGrant: true
      },
      display_operation_id: true,
      default_models_expand_depth: -1

    get "/api/docs/oauth2-redirect", OpenApiSpex.Plug.SwaggerUIOAuth2Redirect, []
  end

  scope "/", GrimoireWeb do
    pipe_through [:browser, :require_authenticated_user]

    post "/users/settings/identities/:provider/link", OIDCController, :request_link
    delete "/users/settings/identities/:provider", OIDCController, :unlink
  end

  scope "/oauth", GrimoireWeb.Oauth do
    pipe_through :api

    post "/token", TokenController, :token
    post "/revoke", RevokeController, :revoke
    post "/introspect", IntrospectController, :introspect
  end

  scope "/openid", GrimoireWeb.Openid do
    pipe_through :api

    get "/userinfo", UserinfoController, :userinfo
    post "/userinfo", UserinfoController, :userinfo
    get "/jwks", JwksController, :jwks_index
  end

  scope "/.well-known", GrimoireWeb.Openid do
    pipe_through :api

    get "/openid-configuration", DiscoveryController, :show
  end

  scope "/oauth", GrimoireWeb.Oauth do
    pipe_through [:browser, :boruta_browser]

    get "/authorize", AuthorizeController, :authorize
  end

  scope "/openid", GrimoireWeb.Openid do
    pipe_through [:browser, :boruta_browser]

    get "/authorize", AuthorizeController, :authorize
  end

  scope "/api", GrimoireWeb do
    pipe_through :api

    get "/health", HealthController, :show
    get "/health/recognition", HealthController, :show_recognition
  end

  scope "/api" do
    pipe_through :api

    get "/openapi", OpenApiSpex.Plug.RenderSpec, spec: GrimoireWeb.ApiSpec
  end

  scope "/api/v1", GrimoireWeb do
    pipe_through [:api, :api_access_token]

    get "/catalog/mtg/cards", CatalogController, :index
    get "/catalog/mtg/cards/:id/prints", CatalogController, :prints
    get "/catalog/mtg/cards/:id", CatalogController, :show
    get "/catalog/mtg/prints/:id", CatalogController, :print_show
    resources "/cards", CardController, except: [:new, :edit]
  end

  # Admin catalog operations stay in the versioned API pipeline because they are
  # bearer-token automation endpoints, not browser or LiveView routes.
  scope "/api/v1/admin", GrimoireWeb.Admin do
    pipe_through [:api, :api_access_token]

    post "/catalog/mtg/import", CatalogImportController, :create
  end

  # Enable LiveDashboard and Swoosh mailbox preview in development
  if Application.compile_env(:grimoire, :dev_routes) do
    # If you want to use the LiveDashboard in production, you should put
    # it behind authentication and allow only admins to access it.
    # If your application does not have an admins-only section yet,
    # you can use Plug.BasicAuth to set up some basic authentication
    # as long as you are also using SSL (which you should anyway).
    import Phoenix.LiveDashboard.Router

    scope "/dev" do
      pipe_through :browser

      live_dashboard "/dashboard", metrics: GrimoireWeb.Telemetry
      forward "/mailbox", Plug.Swoosh.MailboxPreview
    end
  end

  ## Authentication routes

  scope "/", GrimoireWeb do
    pipe_through [:browser, :require_authenticated_user]

    live_session :require_admin_user,
      on_mount: [{GrimoireWeb.UserAuth, :require_admin_user}] do
      live "/admin", AdminLive.Index, :index
      live "/admin/jobs/:id", AdminLive.Show, :show
    end
  end

  scope "/", GrimoireWeb do
    pipe_through [:browser, :require_authenticated_user]

    live_session :require_authenticated_user,
      on_mount: [{GrimoireWeb.UserAuth, :require_authenticated}] do
      live "/catalog/mtg/cards", CatalogLive.Index, :index
      live "/catalog/mtg/cards/:id", CatalogLive.Show, :show
      live "/catalog/mtg/prints/:id", CatalogLive.Show, :print_show

      live "/cards", CardLive.Index, :index
      live "/cards/new", CardLive.Form, :new
      live "/cards/:id", CardLive.Show, :show
      live "/cards/:id/edit", CardLive.Form, :edit

      live "/decks", DeckLive.Index, :index
      live "/decks/new", DeckLive.Form, :new
      live "/decks/:id", DeckLive.Show, :show
      live "/decks/:id/edit", DeckLive.Form, :edit

      # `/analytics` stays inside the authenticated browser pipeline and the
      # existing `live_session :require_authenticated_user` because it is a
      # signed-in LiveView feature, not an API surface.
      live "/analytics", AnalyticsLive.Index, :index

      live "/users/settings", UserLive.Settings, :edit
      live "/users/settings/confirm-email/:token", UserLive.Settings, :confirm_email
    end

    post "/users/update-password", UserSessionController, :update_password
  end

  scope "/", GrimoireWeb do
    pipe_through [:browser]

    live_session :current_user,
      on_mount: [{GrimoireWeb.UserAuth, :mount_current_scope}] do
      live "/users/register", UserLive.Registration, :new
      live "/users/log-in", UserLive.Login, :new
      live "/users/log-in/:token", UserLive.Confirmation, :new
    end

    post "/users/log-in", UserSessionController, :create
    delete "/users/log-out", UserSessionController, :delete
  end
end
