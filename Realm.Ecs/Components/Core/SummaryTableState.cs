using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Represents the current multiplayer summary statistics table display state.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct SummaryTableState
	{
		/// <summary>Whether the table is on screen, kept as a byte so the component stays blittable.</summary>
		public byte VisibleByte;

		/// <summary>Whether the table is on screen, read and written through the byte the struct stores.</summary>
		public bool Visible
		{
			get => VisibleByte != 0;
			set => VisibleByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>The registered identifier of the table title.</summary>
		public int TitleStringId;

		/// <summary>The handle of the header set the table shows.</summary>
		public int HeadersHandle;

		/// <summary>The handle of the row set the table shows.</summary>
		public int RowsHandle;

		/// <summary>
		///     Creates the table state and registers the title, headers and rows it shows. The headers and rows are kept
		///     outside the component because a table is text, and text cannot live in a blittable component.
		/// </summary>
		/// <param name="visible">Whether the table starts on screen.</param>
		/// <param name="title">The title the table shows.</param>
		/// <param name="headers">The column headers, in the order the rows follow.</param>
		/// <param name="rows">The rows, keyed by the first column.</param>
		public SummaryTableState(bool visible, string title, string[] headers, Dictionary<string, string[]> rows)
		{
			VisibleByte = visible ? (byte)1 : (byte)0;
			TitleStringId = StringRegistry.GetOrAdd(title);
			HeadersHandle = ColdPayloadRegistry<string[]>.Register(headers);
			RowsHandle = ColdPayloadRegistry<Dictionary<string, string[]>>.Register(rows);
		}

		/// <summary>The table title, read and written through its registered identifier.</summary>
		public string Title
		{
			get => StringRegistry.Get(TitleStringId);
			set => TitleStringId = StringRegistry.GetOrAdd(value);
		}

		/// <summary>The column headers the table shows.</summary>
		public string[] Headers
		{
			get => ColdPayloadRegistry<string[]>.Get(HeadersHandle)!;
			set => HeadersHandle = ColdPayloadRegistry<string[]>.Register(value);
		}

		/// <summary>The rows the table shows, keyed by the first column.</summary>
		public Dictionary<string, string[]> Rows
		{
			get => ColdPayloadRegistry<Dictionary<string, string[]>>.Get(RowsHandle)!;
			set => RowsHandle = ColdPayloadRegistry<Dictionary<string, string[]>>.Register(value);
		}
	}
}
