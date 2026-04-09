defmodule Grimoire.Recognition.ML.Manifest do
  @moduledoc """
  JSONL readers, writers, and validators for recognition-ML manifests.
  """

  alias Grimoire.Recognition.ML.Schema

  @doc """
  Reads every JSONL row from the given manifest file.
  """
  def read_rows!(path) do
    path
    |> File.stream!([], :line)
    |> Enum.reduce([], fn line, acc ->
      line = String.trim(line)

      if line == "" do
        acc
      else
        [Jason.decode!(line) | acc]
      end
    end)
    |> Enum.reverse()
  end

  @doc """
  Writes JSONL rows to the given manifest file.
  """
  def write_rows!(path, rows) when is_list(rows) do
    path
    |> Path.dirname()
    |> File.mkdir_p!()

    rows
    |> Enum.map(&Jason.encode_to_iodata!/1)
    |> Enum.intersperse("\n")
    |> then(&IO.iodata_to_binary([&1, "\n"]))
    |> then(&File.write!(path, &1))

    path
  end

  @doc """
  Returns a stable SHA-256 digest for the manifest file.
  """
  def digest!(path) do
    path
    |> File.read!()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  @doc """
  Validates a JSONL file against one of the known manifest schemas.
  """
  def validate_file(schema_name, path) do
    {row_count, errors} =
      path
      |> File.stream!([], :line)
      |> Enum.with_index(1)
      |> Enum.reduce({0, []}, fn {line, line_number}, {count, errors} ->
        validate_line(schema_name, String.trim(line), line_number, count, errors)
      end)

    %{
      schema: schema_name,
      path: path,
      digest: digest!(path),
      row_count: row_count,
      valid?: errors == [],
      errors: errors
    }
  end

  defp validate_line(_schema_name, "", _line_number, count, errors), do: {count, errors}

  defp validate_line(schema_name, line, line_number, count, errors) do
    case Jason.decode(line) do
      {:ok, row} ->
        validate_row(schema_name, row, line_number, count, errors)

      {:error, decode_error} ->
        {count,
         errors ++ ["line #{line_number}: invalid JSON (#{Exception.message(decode_error)})"]}
    end
  end

  defp validate_row(schema_name, row, line_number, count, errors) do
    case Schema.validate(schema_name, row) do
      :ok ->
        {count + 1, errors}

      {:error, row_errors} ->
        {count + 1, errors ++ Enum.map(row_errors, &"line #{line_number}: #{&1}")}
    end
  end
end
