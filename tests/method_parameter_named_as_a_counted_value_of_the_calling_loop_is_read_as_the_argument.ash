// expect: wk5r,k2,k2,k3;wk5k2,k2,k3;wk5k2,k2,k3;2650 2531 2308;1000
// A trait method's parameter has the name of a counted value the calling loop binds (`x`), by a
// `let`, by a list pattern, by a tuple pattern. The method is called with another value, a record the
// loop built in place, and reads its fields from the function behind the first parameter.
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

trait Step(a) =
    | step : a -> a -> a

implement Step(Run) =
    | step =
        given (x) ->
            given (o) -> Run(name = "w", go = x.go, jobs = x.name :: x.jobs)

let num (n: Int) = Ashes.Text.fromInt(n)

let key i = "k" + num(i)

let told s =
    given (u: Unit) -> s

let make i =
    Run(name = key(i), go = i + 3
    |> key
    |> told, jobs = [key(i), key(i + 1)])

let show (v: Run) = v.name + v.go(Unit) + Ashes.Text.join(",")(v.jobs)

let recursive bound i n st =
    if i == n
    then st
    else
        let x = make(i)
        in
            let r = Run(name = "r", go = x.go, jobs = x.name :: x.jobs)
            in
                st
                |> Step.step(r)
                |> bound(i + 1)(n)

let recursive listed i n st =
    if i == n
    then st
    else
        match [make(i), make(i + 1)] with
            | x :: _ ->
                st
                |> Step.step(if i % 3 == 0
                then st
                else Run(name = x.name, go = x.go, jobs = x.jobs))
                |> listed(i + 1)(n)
            | [] -> st

let recursive paired i n st =
    if i == n
    then st
    else
        match (make(i), key(i)) with
            | (x, s) ->
                st
                |> Step.step(Run(name = s, go = x.go, jobs = x.jobs))
                |> paired(i + 1)(n)

let recursive sum f i (acc: Int) =
    if i == 200
    then acc
    else
        sum(f)(i + 1)(acc + Ashes.Text.byteLength(i
        |> f
        |> show))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let kept =
    [9
    |> make
    |> bound(0)(3)
    |> show, 9
    |> make
    |> listed(0)(3)
    |> show, 9
    |> make
    |> paired(0)(3)
    |> show]

let sums =
    [sum(given (i) ->
        i
        |> make
        |> bound(0)(i % 7))(0)(0), sum(given (i) ->
        i
        |> make
        |> listed(0)(i % 7))(0)(0), sum(given (i) ->
        i
        |> make
        |> paired(0)(i % 7))(0)(0)]

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.join(";")(kept) + ";" + Ashes.Text.join(" ")(Ashes.Collection.List.map(num)(sums)) + ";" + num(noise))
