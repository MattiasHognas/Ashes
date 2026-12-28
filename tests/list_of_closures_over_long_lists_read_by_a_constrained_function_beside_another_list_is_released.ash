// expect: 3d11003d2100
// A list literal holds closures over records with a hundred texts, read by a function whose type stays
// constrained and that also reads a top-level list. What that function captures has a type that could
// be any closure's, and the program relies on no let of a function literal, so no function type is
// admitted to counted data; the list still releases the closures.
type Item =
    | name: Str
    | tags: List(Str)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive many k n =
    if k == 0
    then []
    else "a" + num(n) :: many(k - 1)(n)

let recursive lenOf (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> lenOf(rest)(acc + 1)

let read (item: Item) =
    given (k: Int) ->
        num(k) + item.name + num(lenOf(item.tags)(0))

let direct n = read(Item(name = "d" + num(n), tags = many(100)(n)))

let junk = many(3)(1)

let recursive callAll xs acc =
    match xs with
        | [] -> acc
        | f :: rest ->
            callAll(rest)(acc + f(lenOf(junk)(0)))

let fs = [direct(1), direct(2)]

""
|> callAll(fs)
|> Ashes.IO.print
