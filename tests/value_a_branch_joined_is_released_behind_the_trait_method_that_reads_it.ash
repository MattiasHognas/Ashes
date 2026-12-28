// expect: S9..;Nz;Sk3.|k3,k3.;k1,k2,k4;Name k2;4;12 711 1505 1080 2049 132;1000
// A loop hands a trait method a value the call alone owns: branches joined into a counted value, a
// `let` with a match behind it, a call. The method answers with a new value, with its argument, with
// a part of it, or with the loop's old state. Every state type is walked once and 200 times.
type State =
    | Name(Str)
    | Jobs(List(Str))
    | Both(Str, List(Str))
    | Zero

trait Step(a) =
    | step : a -> a -> a
    | size : a -> Int

implement Step(Maybe(Str)) =
    | step =
        given (x) ->
            given (o) ->
                match x with
                    | Some(s) -> Some(s + ".")
                    | None -> o
    | size =
        given (x) ->
            match x with
                | Some(s) -> Ashes.Text.byteLength(s)
                | None -> 0

implement Step(Maybe((Str, List(Str)))) =
    | step =
        given (x) ->
            given (o) ->
                match x with
                    | Some((s, js)) -> Some((s + ".", s :: js))
                    | None -> None
    | size =
        given (x) ->
            match x with
                | Some((s, js)) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
                | None -> 0

implement Step(List(Str)) =
    | step =
        given (x) ->
            given (o) -> x
    | size =
        given (x) -> Ashes.Collection.List.length(x)

implement Step(State) =
    | step =
        given (x) ->
            given (o) ->
                match x with
                    | Both(s, js) -> Name(s)
                    | Jobs(js) -> Both("j")(js)
                    | Name(s) -> Name(s)
                    | Zero -> o
    | size =
        given (x) ->
            match x with
                | Name(s) -> Ashes.Text.byteLength(s)
                | Jobs(js) -> Ashes.Collection.List.length(js)
                | Both(s, js) -> Ashes.Collection.List.length(js)
                | Zero -> 0

let num (n: Int) = Ashes.Text.fromInt(n)

let key i = "k" + num(i)

let option i =
    if i % 4 == 0
    then None
    else
        i
        |> key
        |> Some

let paired i =
    if i % 4 == 0
    then None
    else Some((key(i), [key(i + 1)]))

let texts i = [key(i), key(i + 1), key(i + 3)]

let state i =
    match i % 4 with
        | 0 ->
            i
            |> key
            |> Name
        | 1 ->
            i
            |> texts
            |> Jobs
        | 2 ->
            i
            |> texts
            |> Both(key(i))
        | _ -> Zero

let recursive joined i n st =
    if i == n
    then st
    else
        st
        |> Step.step(if i % 2 == 0
        then st
        else Some("9"))
        |> joined(i + 1)(n)

let recursive matched i n st =
    if i == n
    then st
    else
        st
        |> Step.step(let x = paired(i)
        in
            match x with
                | Some((s, js)) -> Some((s, [s + "."]))
                | None -> None)
        |> matched(i + 1)(n)

let recursive whole i n st =
    if i == n
    then st
    else
        st
        |> Step.step(if i % 2 == 0
        then texts(i + 1)
        else st)
        |> whole(i + 1)(n)

let recursive parts i n st =
    if i == n
    then st
    else
        st
        |> Step.step(if i % 3 == 0
        then st
        else state(i))
        |> parts(i + 1)(n)

let recursive sized i n (acc: Int) =
    if i == n
    then acc
    else
        sized(i + 1)(n)(acc + Step.size(let x = paired(i)
        in
            match x with
                | Some((s, js)) -> Some((s, s :: js))
                | None -> None))

let showOption v =
    match v with
        | Some(s) -> "S" + s
        | None -> "N"

let showPaired v =
    match v with
        | Some((s, js)) -> "S" + s + "|" + Ashes.Text.join(",")(js)
        | None -> "N"

let showState v =
    match v with
        | Name(s) -> "Name " + s
        | Jobs(js) -> "Jobs " + Ashes.Text.join(",")(js)
        | Both(s, js) -> "Both " + s + Ashes.Text.join(",")(js)
        | Zero -> "Zero"

let recursive sum f i (acc: Int) =
    if i == 200
    then acc
    else sum(f)(i + 1)(acc + f(i))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let kept =
    [Some("a")
    |> joined(0)(5)
    |> showOption, showOption(joined(0)(1)(None)) + "z", 1
    |> paired
    |> matched(0)(4)
    |> showPaired, []
    |> whole(0)(2)
    |> Ashes.Text.join(","), Zero
    |> parts(0)(4)
    |> showState, 0
    |> sized(0)(2)
    |> num]

let sums =
    [sum(given (i) ->
        None
        |> joined(0)(0)
        |> showOption
        |> Ashes.Text.byteLength)(188)(0), sum(given (i) ->
        i
        |> option
        |> joined(0)(i % 7)
        |> showOption
        |> Ashes.Text.byteLength)(0)(0), sum(given (i) ->
        i
        |> paired
        |> matched(0)(i % 7)
        |> showPaired
        |> Ashes.Text.byteLength)(0)(0), sum(given (i) ->
        Step.size(i
        |> texts
        |> whole(0)(i % 7)) * 2 - 1)(0)(80), sum(given (i) ->
        i
        |> state
        |> parts(0)(i % 7)
        |> showState
        |> Ashes.Text.byteLength)(0)(0), sum(given (i) -> sized(0)(i % 3)(0))(100)(0)]

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.join(";")(kept) + ";" + Ashes.Text.join(" ")(Ashes.Collection.List.map(num)(sums)) + ";" + num(noise))
