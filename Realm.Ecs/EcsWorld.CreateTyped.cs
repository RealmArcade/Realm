using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Realm.Ecs.Services;

namespace Realm.Ecs;

/// <summary>
///     The world's typed construction surface: it creates an entity and gives it its components in one call, so a spawn path
///     states the whole entity instead of creating it empty and filling it afterwards.
/// </summary>
public partial class EcsWorld
{
	/// <summary>Creates an entity that carries one component.</summary>
	/// <typeparam name="T1">The type of the component.</typeparam>
	/// <param name="c1">The component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1>(in T1 c1) where T1 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		return entity;
	}

	/// <summary>Creates an entity that carries two components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2>(in T1 c1, in T2 c2) where T1 : unmanaged where T2 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		return entity;
	}

	/// <summary>Creates an entity that carries three components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3>(in T1 c1, in T2 c2, in T3 c3) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		return entity;
	}

	/// <summary>Creates an entity that carries four components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4>(in T1 c1, in T2 c2, in T3 c3, in T4 c4) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		return entity;
	}

	/// <summary>Creates an entity that carries five components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		return entity;
	}

	/// <summary>Creates an entity that carries six components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		return entity;
	}

	/// <summary>Creates an entity that carries seven components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		return entity;
	}

	/// <summary>Creates an entity that carries eight components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <typeparam name="T8">The type of the eighth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <param name="c8">The eighth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7, T8>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7, in T8 c8) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		Add(entity, c8);
		return entity;
	}

	/// <summary>Creates an entity that carries nine components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <typeparam name="T8">The type of the eighth component.</typeparam>
	/// <typeparam name="T9">The type of the ninth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <param name="c8">The eighth component value.</param>
	/// <param name="c9">The ninth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7, T8, T9>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7, in T8 c8, in T9 c9) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged where T9 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		Add(entity, c8);
		Add(entity, c9);
		return entity;
	}

	/// <summary>Creates an entity that carries ten components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <typeparam name="T8">The type of the eighth component.</typeparam>
	/// <typeparam name="T9">The type of the ninth component.</typeparam>
	/// <typeparam name="T10">The type of the tenth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <param name="c8">The eighth component value.</param>
	/// <param name="c9">The ninth component value.</param>
	/// <param name="c10">The tenth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7, in T8 c8, in T9 c9, in T10 c10) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged where T9 : unmanaged where T10 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		Add(entity, c8);
		Add(entity, c9);
		Add(entity, c10);
		return entity;
	}

	/// <summary>Creates an entity that carries eleven components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <typeparam name="T8">The type of the eighth component.</typeparam>
	/// <typeparam name="T9">The type of the ninth component.</typeparam>
	/// <typeparam name="T10">The type of the tenth component.</typeparam>
	/// <typeparam name="T11">The type of the eleventh component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <param name="c8">The eighth component value.</param>
	/// <param name="c9">The ninth component value.</param>
	/// <param name="c10">The tenth component value.</param>
	/// <param name="c11">The eleventh component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7, in T8 c8, in T9 c9, in T10 c10, in T11 c11) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged where T9 : unmanaged where T10 : unmanaged where T11 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		Add(entity, c8);
		Add(entity, c9);
		Add(entity, c10);
		Add(entity, c11);
		return entity;
	}

	/// <summary>Creates an entity that carries twelve components.</summary>
	/// <typeparam name="T1">The type of the first component.</typeparam>
	/// <typeparam name="T2">The type of the second component.</typeparam>
	/// <typeparam name="T3">The type of the third component.</typeparam>
	/// <typeparam name="T4">The type of the fourth component.</typeparam>
	/// <typeparam name="T5">The type of the fifth component.</typeparam>
	/// <typeparam name="T6">The type of the sixth component.</typeparam>
	/// <typeparam name="T7">The type of the seventh component.</typeparam>
	/// <typeparam name="T8">The type of the eighth component.</typeparam>
	/// <typeparam name="T9">The type of the ninth component.</typeparam>
	/// <typeparam name="T10">The type of the tenth component.</typeparam>
	/// <typeparam name="T11">The type of the eleventh component.</typeparam>
	/// <typeparam name="T12">The type of the twelfth component.</typeparam>
	/// <param name="c1">The first component value.</param>
	/// <param name="c2">The second component value.</param>
	/// <param name="c3">The third component value.</param>
	/// <param name="c4">The fourth component value.</param>
	/// <param name="c5">The fifth component value.</param>
	/// <param name="c6">The sixth component value.</param>
	/// <param name="c7">The seventh component value.</param>
	/// <param name="c8">The eighth component value.</param>
	/// <param name="c9">The ninth component value.</param>
	/// <param name="c10">The tenth component value.</param>
	/// <param name="c11">The eleventh component value.</param>
	/// <param name="c12">The twelfth component value.</param>
	/// <returns>The new entity.</returns>
	public Entity Create<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5, in T6 c6, in T7 c7, in T8 c8, in T9 c9, in T10 c10, in T11 c11, in T12 c12) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged where T9 : unmanaged where T10 : unmanaged where T11 : unmanaged where T12 : unmanaged
	{
		var entity = Create();
		Add(entity, c1);
		Add(entity, c2);
		Add(entity, c3);
		Add(entity, c4);
		Add(entity, c5);
		Add(entity, c6);
		Add(entity, c7);
		Add(entity, c8);
		Add(entity, c9);
		Add(entity, c10);
		Add(entity, c11);
		Add(entity, c12);
		return entity;
	}
}
