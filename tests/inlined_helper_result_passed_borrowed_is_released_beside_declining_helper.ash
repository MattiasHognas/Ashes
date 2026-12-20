// expect: 52y|53y|54y|55y|56y,57y|58y|59y!|52y|52y|1000
// A small helper inlined where it is called leaves a let scope that owns a counted list, so its
// result is copied out into an owned value; passed on borrowed to a call, nothing in the caller
// owned that value. The caller releases it once the call's result is settled. The callees pick
// it or not, return it, wrap it, pair it, keep it in a list, capture it in a returned closure, and
// a loop takes it each iteration. Every result is read after 1,000 further allocations. An unused
// helper declines the closure gate.
type T =
    | L(List(List(Str)))
    | N(T)

let recursive churn k acc =
    match k with
        | 0 -> acc
        | _ -> churn(k - 1)(Ashes.Text.fromInt(k) :: acc)

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let mk n =
    (let junk = churn(50)([])
    in
        let s = Ashes.Text.fromInt(n + len(junk))
        in L([[s, "y"]]))

let recursive show t =
    match t with
        | L((a :: b :: _) :: _) -> a + b
        | N(inner) -> show(inner)
        | _ -> "?"

let pick (b: Bool) (x: T) (y: T) =
    if b
    then x
    else y

let same (x: T) = x

let wrap (x: T) = N(x)

let pair (x: T) (y: T) = (x, y)

let listed (x: T) = [x, x]

let keep (x: T) =
    given (u) -> show(x) + u

let thunk f x =
    given (_u) -> f(x)

let recursive repeat n t =
    match n with
        | 0 -> t
        | _ ->
            t
            |> pick(n % 2 == 0)(mk(n))
            |> repeat(n - 1)

let picked =
    3
    |> mk
    |> pick(true)(mk(2))

let unpicked =
    3
    |> mk
    |> pick(false)(mk(4))

let kept =
    4
    |> mk
    |> same

let wrapped =
    5
    |> mk
    |> wrap

let paired =
    7
    |> mk
    |> pair(mk(6))

let firstOf ts =
    match ts with
        | t :: _ -> show(t)
        | _ -> "?"

let inList =
    8
    |> mk
    |> listed

let closure =
    9
    |> mk
    |> keep

let looped =
    1
    |> mk
    |> repeat(1000)

let noise = churn(1000)([])

let pairText =
    match paired with
        | (a, b) -> show(a) + "," + show(b)

Ashes.IO.print(show(picked) + "|" + show(unpicked) + "|" + show(kept) + "|" + show(wrapped) + "|" + pairText + "|" + firstOf(inList) + "|" + closure("!") + "|" + show(10
|> mk
|> repeat(10)) + "|" + show(looped) + "|" + Ashes.Text.fromInt(len(noise)))
