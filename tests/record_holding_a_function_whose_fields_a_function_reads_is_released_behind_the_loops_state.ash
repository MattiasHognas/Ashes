// expect: k2k5;wk2k5k2,k2,k3;k1k4;k5;1111 1372 1386;1000
// A function answers with a record over the fields of its argument (`x.name`, `x.go`) and never names
// the argument itself. The argument is a call's result, or branches joined into one, and holds a
// function. The answer becomes the state of a loop, is shown at once, or is read through a field of a field.
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

type Outer =
    | inner: Run
    | size: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let key i = "k" + num(i)

let told s =
    given (u: Unit) -> s

let make i =
    Run(name = key(i), go = i + 3
    |> key
    |> told, jobs = [key(i), key(i + 1)])

let wrap i = Outer(inner = make(i), size = i)

let bare (x: Run) (o: Run) = Run(name = x.name, go = x.go, jobs = [])

let more (x: Run) (o: Run) = Run(name = "w" + x.name, go = x.go, jobs = x.name :: x.jobs)

let within (x: Outer) (n: Int) =
    match x.inner with
        | r -> Run(name = r.name, go = r.go, jobs = [])

let show (v: Run) = v.name + v.go(Unit) + Ashes.Text.join(",")(v.jobs)

let recursive loop i n st =
    if i == n
    then st
    else
        st
        |> bare(make(i))
        |> loop(i + 1)(n)

let recursive grown i n st =
    if i == n
    then st
    else
        st
        |> more(if i % 2 == 0
        then make(i)
        else st)
        |> loop(i + 1)(n)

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
    |> loop(0)(3)
    |> show, 9
    |> make
    |> grown(2)(3)
    |> show, 3
    |> within(wrap(1))
    |> show, key(5)]

let sums =
    [sum(given (i) ->
        i
        |> make
        |> loop(0)(i % 7))(0)(0), sum(given (i) ->
        i
        |> make
        |> grown(0)(i % 7))(0)(0), sum(given (i) ->
        within(wrap(i))(i))(0)(0)]

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.join(";")(kept) + ";" + Ashes.Text.join(" ")(Ashes.Collection.List.map(num)(sums)) + ";" + num(noise))
