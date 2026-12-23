// expect: 0;7;14;1866685;1j0a0,b0;1j1a1,b1;1j100000a100000,b100000;5
// A loop steps through a list of records and returns a closure over the one it stops at; the function
// that built the list releases the lists inside the records. The closures come through a function that
// applies its argument twice over, 0, 1, 2 and 100,000 of them in a list, each called once the list is
// made, and three are called after all of it. A thunk kept in a list keeps the closures in the arena.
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

let join xs = Ashes.Text.join(",")(xs)

let labels n = ["a" + num(n), "b" + num(n)]

let recursive pick (xs: List(Item)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k)
        | item :: tail ->
            if n == 0
            then
                given (k: Int) -> num(k) + item.name + join(item.tags)
            else pick(tail)(n - 1)

let make n = pick([Item(name = "i" + num(n), tags = labels(n)), Item(name = "j" + num(n), tags = labels(n))])(1)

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
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)) - 1)

let zero = twice(make)(0)

let one = twice(make)(1)

let last = twice(make)(100000)

let sizeOf n =
    0
    |> lengths(go(n)([]))
    |> num

let sizes = sizeOf(0) + ";" + sizeOf(1) + ";" + sizeOf(2) + ";" + sizeOf(100000)

Ashes.IO.print(sizes + ";" + zero(1) + ";" + one(1) + ";" + last(1) + ";" + num(usedLength))
