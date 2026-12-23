// expect: s7 b2,c37 c37 b27;s7 s7 b2,c3a17 c3b27;b2,b2b27;36000;d49 d4c39;1000;5
// The returned closure reads the rest of the loop's last list, which only the loop holds: in `bare`
// every iteration makes a closure over the rest alone, in `some` every second one does and the others
// hand the old one on. Loops of 0, 1, 2 (and 3) and 100,000 iterations, 1,000 loops of each called
// once, and two closures called again after 1,000 further allocations. A thunk kept in a list keeps
// the closures in the arena.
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

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive bare (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        match registry.names with
            | [] -> f
            | _ :: rest ->
                bare(Registry(names = rest))(given (k: Int) -> Ashes.Text.join(",")(rest) + num(k))(i - 1)

let recursive some (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            match registry.names with
                | [] -> f
                | _ :: rest ->
                    if i % 2 == 0
                    then
                        some(Registry(names = rest))(given (k: Int) -> Ashes.Text.join(",")(rest) + first(context.registry) + num(k))(i - 1)
                    else some(Registry(names = rest))(f)(i - 1)

let names (u: Int) = Registry(names = ["a" + num(1), "b" + num(2), "c" + num(3)])

let ofBare (n: Int) =
    bare(names(n))(given (k: Int) -> "s" + num(k))(n)

let ofSome (n: Int) =
    some(names(n))(given (k: Int) -> "s" + num(k))(n)

let recursive long (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else long(n - 1)("b2" :: acc)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(ofBare(1)(77)) * 3 + Ashes.Text.byteLength(ofSome(2)(77)) + Ashes.Text.byteLength(ofSome(3)(77)))

let tail (u: Int) = Registry(names = ["b" + num(2), "c" + num(3), "d" + num(4)])

let keptBare =
    bare(tail(0))(given (k: Int) -> num(k))(2)

let keptSome =
    some(tail(0))(given (k: Int) -> num(k))(3)

let deepBare =
    bare(Registry(names = long(100001)([])))(given (k: Int) -> num(k))(100000)

let deepSome =
    some(Registry(names = long(100002)([])))(given (k: Int) -> num(k))(100001)

let bares = ofBare(0)(7) + " " + ofBare(1)(7) + " " + ofBare(2)(7) + " " + deepBare(7)

let somes = ofSome(0)(7) + " " + ofSome(1)(7) + " " + ofSome(2)(7) + " " + ofSome(3)(7)

let deeper = deepSome(7)

let total = repeat(1000)(0)

let noise = churn(1000)([])

Ashes.IO.print(bares + ";" + somes + ";" + deeper + ";" + num(total) + ";" + keptBare(9) + " " + keptSome(9) + ";" + num(noise) + ";" + num(usedLength))
