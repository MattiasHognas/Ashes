// expect: 2280 2520 1680
// A library function called by its qualified name hands the caller's list of owners to the function
// it is given, whose record keeps a counted text beside a closure over it.
type Box =
    | name: Str
    | go: Int -> Int

type Pair2 =
    | first: Str
    | inner: Box
    | again: Str

let trimmed (h: Str) =
    Box(name = Ashes.Text.substring(h)(1)(3), go = given (n) -> n + Ashes.Text.length(h))

let trimmedPair (h: Str) = Pair2(first = "p", inner = trimmed(h), again = h)

let other (h: Str) =
    Pair2(first = h, inner = Box(name = "k", go = given (n) -> n), again = "q")

let recursive sizes (xs: List(Pair2)) (n: Int) =
    match xs with
        | [] -> n
        | Pair2 { first = a, inner = Box { name = m, go = r }, again = c } :: rest -> sizes(rest)(n + r(1) + Ashes.Text.byteLength(a + m + c))

let direct (n: Int) =
    sizes(Ashes.Collection.List.map(given (i) -> trimmedPair("barley" + Ashes.Text.fromInt(i)))([4, 5, n]))(0)

let named i = trimmedPair("millet-" + Ashes.Text.fromInt(i))

let piped (n: Int) =
    sizes([n, 6, 7] |> Ashes.Collection.List.map(named))(0)

let consumed (n: Int) =
    [n, n + 1]
    |> Ashes.Collection.List.map(given (i) -> trimmedPair("sorghum" + Ashes.Text.fromInt(i)))
    |> Ashes.Collection.List.foldLeft(given (acc) ->
        given (p) -> acc + sizes([p])(0))(0)

let recursive many (f: Int -> Int) (n: Int) acc =
    if n == 0
    then acc
    else many(f)(n - 1)(acc + f(n % 5))

Ashes.IO.print(Ashes.Text.fromInt(many(direct)(40)(0)) + " " + Ashes.Text.fromInt(many(piped)(40)(0)) + " " + Ashes.Text.fromInt(many(consumed)(40)(0)))
