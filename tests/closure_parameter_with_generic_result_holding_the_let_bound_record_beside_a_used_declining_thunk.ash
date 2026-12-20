// expect: used! 15572 g41 g42 g43 g44 1000
// The declining helper is used: called once, its result printed before the rest.
// The closure parameter returns a Some, a list, a record, and a generic Some holding the let-bound
// record: the copy at each result type keeps what the result holds, read after further allocations.
// A used declining helper sits beside it.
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

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let wrapSome (t: Int) (s: State) = Some(s)

let wrapList (t: Int) (s: State) = [s, s]

let wrapRecord (t: Int) (s: State) = Holder(held = s, tag = t)

let pickSome t s = Some(s)

let someName (m: Maybe(State)) =
    match m with
        | Some(s) -> nameOf(s)
        | None -> "none"

let listName (states: List(State)) =
    match states with
        | [] -> "none"
        | s :: _ -> nameOf(s)

let heldName (h: Holder) = nameOf(h.held)

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 2 == 0)(wrapSome)
        |> someName) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 3 == 0)(wrapList)
        |> listName) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 5 == 0)(wrapRecord)
        |> heldName) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 7 == 0)(pickSome)
        |> someName))

let total = rounds(1000)(0)

let keptSome =
    41
    |> fresh
    |> step(true)(wrapSome)

let keptList =
    42
    |> fresh
    |> step(false)(wrapList)

let keptRecord =
    43
    |> fresh
    |> step(true)(wrapRecord)

let keptGeneric =
    44
    |> fresh
    |> step(false)(pickSome)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + someName(keptSome) + " " + listName(keptList) + " " + heldName(keptRecord) + " " + someName(keptGeneric) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
