// expect: fffactactacthtaghtagidleidlep2
// Lists of functions, of a user type over a function and of a type over that one, made by a call:
// the type of the argument is open, and each use hands them a unit, a number or a string. A value
// is built for a known layout where its type stays open, but never where a function takes the part.
type Act(a) =
    | Act(a -> Str)
    | Idle

type Holder(a) =
    | Holder(List(Act(a)), Str)

let recursive repeat n x acc =
    if n == 0
    then acc
    else repeat(n - 1)(x)(x :: acc)

let run act x =
    match act with
        | Act(f) -> f(x)
        | Idle -> "idle"

let fs =
    repeat(2)(given (_u) -> "f")([])

let acts =
    repeat(2)(Act(given (_u) -> "act"))([])

let held =
    repeat(2)(Holder(repeat(1)(Act(given (_u) -> "h"))([]))("tag"))([])

let idles = repeat(2)(Idle)([])

let pairs =
    (repeat(1)(given (_u) -> "p")([]), repeat(1)(None)([]))

let head xs d =
    match xs with
        | x :: _ -> x
        | [] -> d

let a =
    head(fs)(given (_u) -> "d")(Unit) + head(fs)(given (_u) -> "d")(3) + head(fs)(given (_u) -> "d")("s")

let b =
    run(head(acts)(Idle))(Unit) + run(head(acts)(Idle))(4) + run(head(acts)(Idle))("t")

let c =
    match "none"
    |> Holder([])
    |> head(held) with
        | Holder(xs, t) ->
            run(head(xs)(Idle))(Unit) + t

let d =
    match "none"
    |> Holder([])
    |> head(held) with
        | Holder(xs, t) ->
            run(head(xs)(Idle))("z") + t

let e =
    run(head(idles)(Idle))(Unit) + run(head(idles)(Idle))(5)

let f =
    match pairs with
        | (gs, ns) ->
            head(gs)(given (_u) -> "d")(Unit) + Ashes.Text.fromInt(Ashes.Collection.List.length(Some("q") :: ns))

Ashes.IO.print(a + b + c + d + e + f)
