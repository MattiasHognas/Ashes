// expect: 3 v2 4 v2! p1p2p3p4 d3 tg 1000
type Pairs(a) =
    | Leaf(a)
    | More(Pairs((a, a)))

type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

type Names =
    | next: Int
    | seen: List(Str)

type Marks =
    | level: Int
    | log: List(Str)

type World =
    | names: Names
    | marks: Marks
    | shape: Pairs(Str)
    | deep: Nest(Str)
    | tag: Str

let name : Names -> (Str, Names) =
    given (names) -> ("v" + Ashes.Text.fromInt(names.next), (names with next = names.next + 1, seen = "v" + Ashes.Text.fromInt(names.next) :: names.seen))

let mark : Marks -> Str -> (Int, Marks) =
    given (marks) ->
        given (text) -> (marks.level, (marks with level = marks.level + 1, log = text + "!" :: marks.log))

let recursive step (n: Int) (world: World) =
    if n == 0
    then world
    else
        match name(world.names) with
            | (text, nextNames) ->
                match mark(world.marks)(text) with
                    | (_, nextMarks) -> step(n - 1)((world with names = nextNames, marks = nextMarks))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let firstOr (xs: List(Str)) =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let shapeText (shape: Pairs(Str)) =
    match shape with
        | More(More(Leaf(((a, b), (c, d))))) -> a + b + c + d
        | _ -> "other"

let deepText (deep: Nest(Str)) =
    match deep with
        | N(N(N(L(a :: _)))) ->
            match a with
                | b :: _ ->
                    match b with
                        | x :: _ -> x
                        | [] -> "e1"
                | [] -> "e2"
        | _ -> "other"

let start = World(names = Names(next = 0, seen = []), marks = Marks(level = 0, log = ["m" + "0"]), shape = More(More(Leaf((("p" + "1", "p" + "2"), ("p" + "3", "p" + "4"))))), deep = N(N(N(L([[["d" + "3"]]])))), tag = "t" + "g")

let world = step(3)(start)

let n =
    count(churn(1000)([]))(0)

let names = world.names

let marks = world.marks

Ashes.IO.print(Ashes.Text.fromInt(names.next) + " " + firstOr(names.seen) + " " + Ashes.Text.fromInt(count(marks.log)(0)) + " " + firstOr(marks.log) + " " + shapeText(world.shape) + " " + deepText(world.deep) + " " + world.tag + " " + Ashes.Text.fromInt(n))
