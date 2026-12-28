// expect: used! a1?1=a1? b2?2b2?=b2? tc3?c3? 1000 550000
// A let shadowing a closure literal with a conditional whose other arm is a call taking a closure
// literal (`thunk(given (s) -> s + tag)("t" + tag)`) escapes with the function's result, beside a
// helper whose captured type variable leaves the closures' type without a complete counted copy.
// The call's literal copies the counted string it captures into the arena, so the string is
// released at the end of its scope. Called after 1,000 further allocations, and made in a loop.
// Beside a used declining thunk.
let tagOf (xs: List(Str)) (m: Str) =
    match xs with
        | h :: _ -> h + m
        | [] -> "none"

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let compose f g =
    given (x) ->
        x
        |> g
        |> f

let apply f x = f(x)

let keepV v (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y: Str) ->
                match (v, y) with
                    | (_, s) -> s + tag + "v"
        in
            let h2 =
                given (y) -> h1(y) + h1("+")
            in
                let mk (k: Int) =
                    given (x) ->
                        x + k
                        |> Ashes.Text.fromInt
                        |> h2
                in mk(2))

let keepS (flag: Bool) (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h1 =
                if flag
                then h1
                else
                    compose(given (s: Str) -> s + tag)(h1)
            in
                let h2 =
                    given (y) ->
                        h1(y) + apply(given (z: Str) -> z + tag)("=")
                in h2)

let keepT (flag: Bool) (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h1 =
                if flag
                then h1
                else
                    thunk(given (s: Str) -> s + tag)("t" + tag)
            in h1)

let recursive loop i acc =
    match i with
        | 0 -> acc
        | _ ->
            loop(i - 1)(acc + Ashes.Text.byteLength(keepT(i % 2 == 0)(["c" + Ashes.Text.fromInt(i % 7)])("1")))

let a = keepS(true)(["a" + Ashes.Text.fromInt(1)])

let b = keepS(false)(["b" + Ashes.Text.fromInt(2)])

let t = keepT(false)(["c" + Ashes.Text.fromInt(3)])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + a("1") + " " + b("2") + " " + t("") + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
