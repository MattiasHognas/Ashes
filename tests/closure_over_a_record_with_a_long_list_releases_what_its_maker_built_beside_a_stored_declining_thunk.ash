// expect: 0;302;604;1208000;302;302;1000;5
// A loop returns a closure over a record that holds a list of a hundred texts, too long to copy once
// more: the function that built the list hands it to its caller with the closure. 0, 1, 2 and 4,000
// closures in a list, through a function that applies its argument twice over, are called once the
// list is made, and two kept ones after 1,000 further allocations. A thunk kept in a list keeps the
// closures in the arena.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedLength =
    match storedThunks with
        | t :: _ ->
            Unit
            |> t
            |> Ashes.Text.byteLength
        | [] -> 0

type Item =
    | name: Str
    | tags: List(Str)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive many k n =
    if k == 0
    then []
    else "a" + num(n % 10) :: many(k - 1)(n)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive pick (xs: List(Item)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k)
        | item :: tail ->
            if n == 0
            then
                given (k: Int) -> num(k) + item.name + Ashes.Text.join(",")(item.tags)
            else pick(tail)(n - 1)

let make n = pick([Item(name = "i", tags = many(100)(n)), Item(name = "jj", tags = many(100)(n))])(1)

let app f x = f(x)

let twice f x =
    app(app(f))(x)

let recursive go n acc =
    if n == 0
    then acc
    else go(n - 1)(twice(make)(n) :: acc)

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let keptDirect = make(3)

let keptThrough = twice(make)(4)

let sizeOf n =
    0
    |> lengths(go(n)([]))
    |> num

let sizes = sizeOf(0) + ";" + sizeOf(1) + ";" + sizeOf(2) + ";" + sizeOf(4000)

let noise = churn(1000)([])

let late =
    num(1
    |> keptDirect
    |> Ashes.Text.byteLength) + ";" + num(1
    |> keptThrough
    |> Ashes.Text.byteLength)

Ashes.IO.print(sizes + ";" + late + ";" + num(noise) + ";" + num(usedLength))
