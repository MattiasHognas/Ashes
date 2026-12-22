// expect: used! a3!5 a3!a3!? 40ab7! 1000
// `let s = s` inside a function rebinds the name to the value it already names: the binding is the
// same owner, not an alias of itself (which never resolved, and hung the compiler). A string
// rebound once and kept by a returned closure, rebound twice and stored in a list, and a local
// trait-constrained function rebound and returned, all read after further allocations. Beside a
// used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let suffixer (t: Str) =
    (let s = t + "!"
    in
        let s = s
        in
            given (u: Int) -> s + Ashes.Text.fromInt(u))

let twice (t: Str) =
    (let s = t + "!"
    in
        let s = s
        in
            let s = s
            in [s, s + "?"])

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let pairUp = pairUp
            in pairUp)

let k = suffixer("a" + Ashes.Text.fromInt(3))

let l = twice("a" + Ashes.Text.fromInt(3))

let kept = make(["ab" + Ashes.Text.fromInt(7), "cd"])

let noise = churn(1000)([])

let both =
    match l with
        | x :: y :: _ -> x + y
        | _ -> "short"

match kept(20) with
    | (v, t) ->
        Ashes.IO.print(usedThunk(Unit) + " " + k(5) + " " + both + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
