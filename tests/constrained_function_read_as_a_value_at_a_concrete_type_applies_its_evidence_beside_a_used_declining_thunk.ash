// expect: used! 40top 40ab! 40ab! 40ab! 40ab! 40ab! 1000
// A trait-constrained function read as a value at a concrete function type, not called and not
// passed as an argument: stored in an annotated list, a record field or a constructor, or the
// value of a match arm or an `if` arm joined with an evidence application. The read applies the
// evidence (the dictionary-taking closure was stored as it is and later called as a plain
// closure: garbage or a crash). Top-level and local functions capturing a string, read after
// further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Holder =
    | fn: Int -> (Int, Str)
    | n: Int

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show (r: (Int, Str)) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let keep (h: Int -> (Int, Str)) = h

let pairTop x = (x + x, "top" + "")

let topList : List(Int -> (Int, Str)) = [pairTop, pairTop]

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let l : List(Int -> (Int, Str)) = [pairUp]
            in
                let s : Maybe(Int -> (Int, Str)) = Some(pairUp)
                in
                    let arm =
                        match xs with
                            | [] -> keep(pairUp)
                            | _ :: _ -> pairUp
                    in
                        let joined =
                            if Ashes.Collection.List.length(xs) == 2
                            then pairUp
                            else keep(pairUp)
                        in (l, Holder(fn = pairUp, n = 1), s, arm, joined))

let kept = make(["a" + "b", "cd"])

let noise = churn(1000)([])

let first (fs: List(Int -> (Int, Str))) =
    match fs with
        | f :: _ ->
            20
            |> f
            |> show
        | [] -> "empty"

match kept with
    | (l, holder, s, arm, joined) ->
        let fromSome =
            match s with
                | Some(f) ->
                    20
                    |> f
                    |> show
                | None -> "none"
        in
            Ashes.IO.print(usedThunk(Unit) + " " + first(topList) + " " + first(l) + " " + show(holder.fn(20)) + " " + fromSome + " " + show(arm(20)) + " " + show(joined(20)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
