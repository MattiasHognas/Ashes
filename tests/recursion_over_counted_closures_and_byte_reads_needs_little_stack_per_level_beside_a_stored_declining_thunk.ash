// expect: 1800090000 400000used!
// A map over closures that recurses, since beside the stored thunk its cells are not counted, goes
// 60,000 levels deep on an ordinary stack, and a recursion reading a byte per level 120,000: what the
// program would write if an allocation or the read failed takes no room in their frames.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let mk (t: Int) =
    given (u: Unit) -> t

let up (f: Unit -> Int) =
    given (u: Unit) -> f(u) + 1

let recursive items (n: Int) (acc: List(Unit -> Int)) =
    if n <= 0
    then acc
    else items(n - 1)(mk(n) :: acc)

let recursive map (xs: List(Unit -> Int)) =
    match xs with
        | [] -> []
        | e :: rest -> up(e) :: map(rest)

let recursive total (xs: List(Unit -> Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(Unit))

let recursive sum b (n: Int) =
    if n <= 0
    then 0
    else
        Ashes.Byte.length(b) + (if Ashes.Byte.get(b)(n % 3) == 20u8
        then 1
        else 0) + sum(b)(n - 1)

Ashes.IO.print(Ashes.Text.fromInt(total([]
|> items(60000)
|> map)(0)) + " " + Ashes.Text.fromInt(sum(Ashes.Byte.appendByte(Ashes.Byte.appendByte(Ashes.Byte.singleton(10u8))(20u8))(30u8))(120000)) + usedThunk(0))
