// A record of foreign handles read by helpers returning handles is released at the end of its let:
// a handle result cannot hold an Ashes closure that read the record.
// expect: 0
external type Cell
external calloc(Int, Int) -> Cell
external find(Cell, Int, Int) -> Cell = "memchr"
external diff(Cell, Cell, Int) -> Int = "memcmp"

let malloc n = calloc(n)(1)

let pick c n = find(c)(n)(1)

type Blocks =
    | first: Cell
    | second: Cell
    | third: Cell
    | last: Cell

let create c = Blocks(first = pick(c)(0), second = pick(c)(0), third = pick(c)(0), last = pick(c)(0))

let check c blocks =
    find(blocks.first)(diff(blocks.second)(c)(0))(1)

let step c blocks =
    (let _ = diff(blocks.third)(c)(0)
    in pick(blocks.first)(0))

let parts c = (pick(c)(0), 1)

let run c =
    (let slot = pick(c)(0)
    in
        match parts(c) with
            | (l, n) ->
                match parts(slot) with
                    | (r, m) ->
                        let blocks = create(c)
                        in
                            let _ = check(l)(blocks)
                            in
                                let _ = step(r)(blocks)
                                in
                                    let _ = diff(blocks.last)(c)(0)
                                    in pick(slot)(n + m - 2))

let recursive loop c i acc =
    if i == 0
    then acc
    else
        loop(c)(i - 1)(acc + diff(run(c))(c)(0))

0
|> loop(malloc(1))(10)
|> Ashes.IO.print
