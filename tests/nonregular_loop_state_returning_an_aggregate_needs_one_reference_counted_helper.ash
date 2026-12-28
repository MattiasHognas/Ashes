// A non-regular recursive type's constructors mention strictly larger instantiations of the type
// itself (N(Nest(List(a)))). Its loop state flows through reference-counted helpers — normalizers,
// droppers — whose caches must key one helper per declaration: a helper per instantiation would
// never repeat for the growing instantiations. The base case returns an aggregate holding the
// non-regular-typed parameter, so the aggregate's deep copy walks into the nested instantiation.
// expect: done 3
type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

let recursive f (i: Int) (n: Nest(Int)) (acc: Int) =
    if i == 0
    then (n, acc)
    else f(i - 1)(N(L([7])))(acc + 1)

match f(3)(L(1))(0) with
    | (_, acc) -> Ashes.IO.print("done " + Ashes.Text.fromInt(acc))
