// expect: a1 b1 b2 none a1
// file-bytes: half_read_first.txt = 61 31 0A 61 32 0A 61 33 0A
// file-bytes: half_read_second.txt = 62 31 0A 62 32 0A
import Ashes.IO
import Ashes.IO.File
// The second file gets the number of the first one, whose other lines were read ahead.
let line file =
    match Ashes.IO.File.readLine(file) with
        | None -> "none"
        | Some(text) -> text

let opened path =
    match Ashes.IO.File.open(path) with
        | Ok(file) -> file
        | Error(message) -> Ashes.IO.panic(message)

let firstLine path =
    (let file = opened(path)
    in line(file))

let twoLines path =
    (let file = opened(path)
    in
        let a = line(file)
        in
            let b = line(file)
            in
                let c = line(file)
                in a + " " + b + " " + c)

let one = firstLine("half_read_first.txt")

let two = twoLines("half_read_second.txt")

let three = firstLine("half_read_first.txt")

Ashes.IO.print(one + " " + two + " " + three)
