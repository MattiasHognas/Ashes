// expect: k51,k512;k5,k52;k52,k522;k5,k52;k53,k532;k5,k52;k5t,k5t2;lit,lit2;k5pk5p,2k5p;k5pk5w,k5w2;k5wk5a/1,k5a/2;k5y,k5y!;none,k5n?;sk54321,sk543212;1000k5t,k5t2;
type Box =
    | name: Str
    | run: Int -> Str

type Pair =
    | first: Str
    | inner: Box
    | again: Str

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let box h =
    Box(name = h, run = given (n) -> h + Ashes.Text.fromInt(n))

let nested h =
    Pair(first = h, inner = Box(name = h, run = given (n) -> Ashes.Text.fromInt(n) + h), again = h)

let twice h =
    Box(name = h, run = given (n) ->
        if n > 3
        then h
        else
            ((given (m: Int) -> h + Ashes.Text.fromInt(m)))(n))

let applied h =
    (let f =
        given (n: Int) -> h + "/" + Ashes.Text.fromInt(n)
    in Box(name = f(1), run = f))

let either (c: Bool) h =
    if c
    then
        Box(name = h, run = given (n) -> h + "!")
    else
        Box(name = "none", run = given (n) -> h + "?")

let through f x = f(x)

let show b = b.name + "," + b.run(2) + ";"

let recursive boxes (n: Int) (s: Str) acc =
    if n == 0
    then acc
    else boxes(n - 1)(s)(box(s + Ashes.Text.fromInt(n)) :: box(s) :: acc)

let recursive all bs (acc: Str) =
    match bs with
        | [] -> acc
        | b :: rest -> all(rest)(acc + show(b))

let recursive last (n: Int) b =
    if n == 0
    then b
    else
        n % 10
        |> b.run
        |> box
        |> last(n - 1)

let text = "k" + Ashes.Text.fromInt(5)

let held = boxes(3)(text)([])

let one = through(box)(text + "t")

let lit = box("lit")

let inPair = nested(text + "p")

let two = twice(text + "w")

let app = applied(text + "a")

let yes = either(true)(text + "y")

let no =
    through(either(false))(text + "n")

let end =
    "s" + text
    |> box
    |> last(4)

let churned = churn(1000)([])

let pairText p =
    match p with
        | Pair { first = f, inner = i, again = a } -> f + show(i) + a

Ashes.IO.print(all(held)("") + show(one) + show(lit) + pairText(inPair) + show(two) + two.run(9) + show(app) + show(yes) + show(no) + show(end) + Ashes.Text.fromInt(churned) + show(one))
