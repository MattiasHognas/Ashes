// expect: start1,start2,start3292 r16,r16,g16292 g23,g23,g13292 g23,g23,g13292 g23,g23,g13292 used!
// A loop's next record is the last one or a call's result, picked by an if or a match, beside a closure
// over a record holding the last one. The closure is also built over the picked value itself, by name,
// and is called after the loop and further allocations.
// Beside a stored declining thunk.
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

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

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

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let grow (registry: Registry) (i: Int) =
    match registry with
        | Registry { names = names } -> Registry(names = "g" + Ashes.Text.fromInt(i) :: names)

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(grow(registry)(i))(given (k) ->
                nameOf(context) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let start (k: Int) = "start" + Ashes.Text.fromInt(k)

let describe (f: Int -> Str) (i: Int) =
    Ashes.Text.fromInt(Ashes.Text.byteLength(f(i)) % 7)

let recursive picked (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f(1)
    else
        let c = Context(registry = registry, depth = i)
        in
            picked(if i % 2 == 0
            then grow(registry)(i)
            else registry)(given (k) -> nameOf(c) + describe(f)(k))(i - 1)

let recursive nested (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f(2)
    else
        let c = Context(registry = registry, depth = i)
        in
            nested(match i % 4 with
                | 0 -> registry
                | 1 ->
                    if i % 3 == 0
                    then fresh(i)
                    else
                        grow(grow(registry)(i))(i + 1)
                | _ ->
                    grow(fresh(i))(i))(given (k) -> nameOf(c) + describe(f)(k))(i - 1)

// The picked value has a name, and the closure holds it.
let recursive named (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f(3)
    else
        let next = grow(registry)(i)
        in
            let c = Context(registry = next, depth = i)
            in
                named(if i % 2 == 0
                then next
                else registry)(given (k) -> nameOf(c) + describe(f)(k))(i - 1)

let run (n: Int) =
    picked(fresh(n))(start)(n) + "," + nested(fresh(n))(start)(n) + "," + named(fresh(n))(start)(n) + Ashes.Text.fromInt(noise(100)(0))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(40) + " " + usedThunk(0))
