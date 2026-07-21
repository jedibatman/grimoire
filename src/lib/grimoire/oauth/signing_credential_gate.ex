defmodule Grimoire.Oauth.SigningCredentialGate do
  @moduledoc """
  Refuses ordinary application startup when persisted signing state is unsafe.

  The gate runs immediately after the repository starts and before any job,
  PubSub, provider, or HTTP process can use an OAuth client.
  """

  use GenServer

  alias Grimoire.Oauth.SigningCredentialAudit
  alias Grimoire.Repo

  @failure_code :signing_credential_startup_refused
  @remediation_message "OIDC signing credentials are not safe for provider use. Keep the application stopped, run the no-start signing-credential audit, and complete explicit local remediation."

  @doc false
  def start_link(opts \\ []) do
    case Keyword.get(opts, :name, __MODULE__) do
      nil -> GenServer.start_link(__MODULE__, opts)
      name -> GenServer.start_link(__MODULE__, opts, name: name)
    end
  end

  @doc "Returns the fixed startup-remediation guidance."
  @spec remediation_message() :: binary()
  def remediation_message, do: @remediation_message

  @doc "Runs the startup audit in a short transaction and returns no report data."
  @spec check(module()) :: :ok | {:error, :signing_credential_startup_refused}
  def check(repo \\ Repo) do
    case repo.transaction(
           fn -> SigningCredentialAudit.audit_in_transaction(repo) end,
           log: false
         ) do
      {:ok, {:ok, _report}} -> :ok
      _failure -> {:error, @failure_code}
    end
  rescue
    _error -> {:error, @failure_code}
  catch
    _kind, _reason -> {:error, @failure_code}
  end

  @impl true
  def init(opts) do
    repo = Keyword.get(opts, :repo, Repo)

    case check(repo) do
      :ok -> {:ok, %{}}
      {:error, @failure_code} -> {:stop, {@failure_code, @remediation_message}}
    end
  end
end
