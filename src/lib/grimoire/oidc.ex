defmodule Grimoire.OIDC do
  @moduledoc """
  Runtime-configured external OIDC provider integration built on Assent.
  """

  alias Assent.Strategy.OIDC

  @type provider :: %{
          slug: String.t(),
          label: String.t(),
          base_url: String.t(),
          client_id: String.t(),
          client_secret: String.t() | nil,
          client_authentication_method: String.t(),
          scope: String.t()
        }

  @doc """
  Returns the configured external providers.
  """
  @spec providers() :: [provider()]
  def providers do
    :grimoire
    |> Application.get_env(:oidc_providers, %{})
    |> Enum.map(fn {slug, attrs} -> normalize_provider(slug, attrs) end)
    |> Enum.sort_by(& &1.slug)
  end

  @doc """
  Returns a single configured provider or `:error` when the slug is unknown.
  """
  @spec fetch_provider(String.t()) :: {:ok, provider()} | :error
  def fetch_provider(provider_slug) when is_binary(provider_slug) do
    case Enum.find(providers(), &(&1.slug == provider_slug)) do
      nil -> :error
      provider -> {:ok, provider}
    end
  end

  @doc """
  Starts an authorization request for the given provider.
  """
  def authorize_url(provider_slug, redirect_uri) when is_binary(redirect_uri) do
    with {:ok, provider} <- fetch_provider(provider_slug) do
      provider
      |> strategy_config(redirect_uri)
      |> OIDC.authorize_url()
    end
  end

  @doc """
  Completes an authorization callback using stored session parameters.
  """
  def callback(provider_slug, redirect_uri, params, session_params) do
    with {:ok, provider} <- fetch_provider(provider_slug) do
      provider
      |> strategy_config(redirect_uri)
      |> Keyword.put(:session_params, session_params)
      |> OIDC.callback(params)
    end
  end

  defp strategy_config(provider, redirect_uri) do
    [
      client_id: provider.client_id,
      client_secret: provider.client_secret,
      client_authentication_method: provider.client_authentication_method,
      base_url: provider.base_url,
      nonce: generate_nonce(),
      openid_default_scope: "",
      authorization_params: [scope: provider.scope],
      redirect_uri: redirect_uri
    ]
    |> Enum.reject(fn {_key, value} -> is_nil(value) end)
  end

  defp generate_nonce do
    16
    |> :crypto.strong_rand_bytes()
    |> Base.url_encode64(padding: false)
  end

  defp normalize_provider(slug, attrs) when is_list(attrs),
    do: normalize_provider(slug, Map.new(attrs))

  defp normalize_provider(slug, attrs) when is_map(attrs) do
    %{
      slug: slug,
      label: provider_attr(attrs, :label, Macro.camelize(slug)),
      base_url: provider_attr(attrs, :base_url),
      client_id: provider_attr(attrs, :client_id),
      client_secret: provider_attr(attrs, :client_secret),
      client_authentication_method:
        provider_attr(attrs, :client_authentication_method, "client_secret_basic"),
      scope: provider_attr(attrs, :scope, "openid profile email")
    }
  end

  defp provider_attr(attrs, key, default \\ nil) do
    Map.get(attrs, Atom.to_string(key)) || Map.get(attrs, key) || default
  end
end
