// expect: s7 b2,c3a17 c3b27 b2b27;18000;d4c39;1000;5
// Each iteration's successor closure reads the rest of the loop's registry and a let-bound record over
// the whole of it, and the rest is the next iteration's registry. Loops of 0, 1, 2 and 100,000
// iterations (the list runs out) return their last closure, and 1,000 loops of two are called once
// each; one closure is called again after 1,000 further allocations. A thunk kept in a list keeps the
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

type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let first (r: Registry) =
    match r.names with
        | [] -> "none"
        | x :: _ -> x

let names (n: Int) = ["a" + num(1), "b" + num(2), "c" + num(3)]

let recursive part (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            match registry.names with
                | [] -> f
                | _ :: rest ->
                    part(Registry(names = rest))(given (k: Int) -> Ashes.Text.join(",")(rest) + first(context.registry) + num(k))(i - 1)

let start (n: Int) =
    part(Registry(names = names(n)))(given (k: Int) -> "s" + num(k))(n)

let recursive long (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else long(n - 1)("b2" :: acc)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(start(2)(77)) * 3)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let kept =
    part(Registry(names = ["b" + num(2), "c" + num(3), "d" + num(4)]))(given (k: Int) -> num(k))(2)

let deep =
    part(Registry(names = long(100001)([])))(given (k: Int) -> num(k))(100000)

let loops = start(0)(7) + " " + start(1)(7) + " " + start(2)(7) + " " + deep(7)

let total = repeat(1000)(0)

let noise = churn(1000)([])

Ashes.IO.print(loops + ";" + num(total) + ";" + kept(9) + ";" + num(noise) + ";" + num(usedLength))
