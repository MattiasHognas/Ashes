// expect: 9000 2
import Ashes.IO
import Ashes.IO.File
type Named(a) =
    | name: Str
    | item: a

type Tree(a) =
    | Tree(a, List(Tree(a)))

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let opened (n: Int) =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> file
        | Error(m) -> Ashes.IO.panic(m)

let named n =
    (let holder = Named(name = "n" + Ashes.Text.fromInt(n), item = opened(n))
    in state(holder.item))

let unread n =
    (let holder = Named(name = "n" + Ashes.Text.fromInt(n), item = opened(n))
    in 1)

let tree n =
    (let whole =
        Tree(opened(n))([Tree(opened(n))([]), Tree(opened(n))([])])
    in 1)

let plain = Named(name = "plain", item = 2)

// Each round closes its files once, or the rounds run out of them.
let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + named(n) + unread(n) + tree(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " " + Ashes.Text.fromInt(plain.item))
