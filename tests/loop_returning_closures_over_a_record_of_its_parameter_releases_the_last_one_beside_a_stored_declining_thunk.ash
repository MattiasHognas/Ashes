// expect: s7 r5/7 r1/7 r1/7;4000;r1/9;1000;5
// Each iteration's successor closure reads a let-bound record over the loop's registry, which the next
// iteration replaces. Loops of 0, 1, 2 and 100,000 iterations return their last closure, and 1,000
// loops of two are called once each; one closure is called again after 1,000 further allocations. A
// thunk kept in a list keeps the closures in the arena.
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

type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let nameOf (context: Context) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i - 1), "s" + Ashes.Text.fromInt(i)])

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            let seen =
                Ashes.Text.byteLength(f(i)) * 0
            in
                drive(fresh(i))(given (k) -> nameOf(context) + "/" + Ashes.Text.fromInt(k + seen))(i - 1)

let start (n: Int) =
    drive(fresh(6))(given (k) -> "s" + Ashes.Text.fromInt(k))(n)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(start(2)(7)))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + Ashes.Text.fromInt(n) :: acc)

let kept = start(3)

let loops = start(0)(7) + " " + start(1)(7) + " " + start(2)(7) + " " + start(100000)(7)

let total = repeat(1000)(0)

let noise = churn(1000)([])

Ashes.IO.print(loops + ";" + Ashes.Text.fromInt(total) + ";" + kept(9) + ";" + Ashes.Text.fromInt(noise) + ";" + Ashes.Text.fromInt(usedLength))
