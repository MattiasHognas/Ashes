// expect: 6393 g41 1000
// The generic function is called through another generic function that passes the closure on: the
// outer one is copied too, so the inner call is settled and routed to its own copy.
// An unused declining helper sits beside it.
type State =
    | names: List(Str)
    | depth: Int

type Holder =
    | held: State
    | tag: Int

let fresh (k: Int) = State(names = ["a" + Ashes.Text.fromInt(k)], depth = k)

let grow (state: State) = state with names = "g" + Ashes.Text.fromInt(state.depth) :: state.names

let step (flag: Bool) lower (state: State) =
    (let routed = grow(state)
    in
        if flag
        then lower(1)(routed)
        else lower(0)(routed))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let headOf (names: List(Str)) =
    match names with
        | [] -> "none"
        | h :: _ -> h

let nameOf (s: State) = headOf(s.names)

let thunk f x =
    given (_u) -> f(x)

let outer flag lower (state: State) = step(flag)(lower)(state)

let count (t: Int) (s: State) = t + Ashes.Collection.List.length(s.names)

let wrapSome (t: Int) (s: State) = Some(s)

let someName (m: Maybe(State)) =
    match m with
        | Some(s) -> nameOf(s)
        | None -> "none"

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + outer(n % 2 == 0)(count)(fresh(n)) + Ashes.Text.byteLength(n
        |> fresh
        |> outer(n % 3 == 0)(wrapSome)
        |> someName))

let total = rounds(1000)(0)

let kept =
    41
    |> fresh
    |> outer(true)(wrapSome)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + someName(kept) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
