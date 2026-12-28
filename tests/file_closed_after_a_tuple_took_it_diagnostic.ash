// expect-compile-error: ASH008
import Ashes.IO
import Ashes.IO.File
match Ashes.IO.File.open("/etc/hostname") with
    | Error(m) -> Ashes.IO.print(m)
    | Ok(f) ->
        let p = (f, 1)
        in
            let b = Ashes.IO.File.close(f)
            in Ashes.IO.print("stored then closed")
